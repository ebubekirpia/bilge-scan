#!/usr/bin/env python3
"""
Uygulamayla dağıtılan tüm NuGet paketlerini (doğrudan + geçişli) sürüm ve lisans bilgisiyle listeler.
Lists every NuGet package shipped with the app (direct + transitive) with version and licence.

Kullanım / Usage (repo kökünde, restore sonrası / from repo root, after restore):
    python3 tools/licenses/list_packages.py > docs/project-memory/license-inventory.md

Her paket güncellemesinden sonra çalıştırın ve THIRD-PARTY-NOTICES.md ile karşılaştırın.
Run after every package update and compare with THIRD-PARTY-NOTICES.md.
"""
import json
import os
import re
import subprocess
import sys

PROJECT = "src/BilgeScan.App/BilgeScan.App.csproj"


def main():
    out = subprocess.run(
        ["dotnet", "list", PROJECT, "package", "--include-transitive", "--format", "json"],
        check=True, capture_output=True, text=True).stdout
    data = json.loads(out)
    packages = {}
    for project in data["projects"]:
        for fw in project.get("frameworks", []):
            for kind in ("topLevelPackages", "transitivePackages"):
                for p in fw.get(kind, []):
                    packages[p["id"]] = p["resolvedVersion"]

    root = os.environ.get("NUGET_PACKAGES") or os.path.expanduser("~/.nuget/packages")
    print("| Paket / Package | Sürüm / Version | Lisans (nuspec) / Licence |")
    print("|---|---|---|")
    for pid, ver in sorted(packages.items(), key=lambda t: t[0].lower()):
        nuspec = os.path.join(root, pid.lower(), ver, pid.lower() + ".nuspec")
        text = open(nuspec, encoding="utf-8-sig").read() if os.path.exists(nuspec) else ""
        lic = re.search(r'<license type="(\w+)">([^<]+)</license>', text)
        url = re.search(r"<licenseUrl>([^<]+)</licenseUrl>", text)
        if lic:
            value = lic.group(2) if lic.group(1) == "expression" else f"dosya / file: {lic.group(2)}"
        elif url:
            value = f"URL: {url.group(1)}"
        else:
            value = "**BELİRTİLMEMİŞ / NOT DECLARED — elle doğrula / verify manually**"
        print(f"| {pid} | {ver} | {value} |")


if __name__ == "__main__":
    sys.exit(main())
