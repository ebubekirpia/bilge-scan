using System.Net;
using System.Security.Cryptography;
using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Ocr;

/// <summary>Official, pinned Tesseract fast models. No document data is uploaded.</summary>
internal static class OcrLanguagePacks
{
    internal const string SourceCommit = "65727574dfcd264acbb0c3e07860e4e9e9b22185";
    internal sealed record Pack(OcrLanguage Language, string Code, int Bytes, string Sha256);
    internal static IReadOnlyList<Pack> All { get; } =
    [
        new(OcrLanguage.German, "deu", 1525436, "19D219BBB6672C869D20A9636C6816A81EB9A71796CB93EBE0CB1530E2CDB22D"),
        new(OcrLanguage.French, "fra", 1130365, "CED037562E8C80C13122DECE28DD477D399AF80911A28791A66A63AC1E3445CA"),
        new(OcrLanguage.Spanish, "spa", 2294433, "6F2E04D02774A18F01BED44B1111F2CD7F3BA7AC9DC4373CD3F898A40EA6B464"),
        new(OcrLanguage.Italian, "ita", 2701314, "B8F89E1E785118DAC4D51AE042C029A64EDB5C3EE42EF73027A6D412748D8827"),
        new(OcrLanguage.Russian, "rus", 3861738, "E16E5E036CCE1D9EC2B00063CF8B54472625B9E14D893A169E2B0DEDEB4DF225"),
        new(OcrLanguage.Arabic, "ara", 1432056, "E3206D3DC87FD50C24A0FB9F01838615911D25168F4E64415244B67D2BB3E729"),
    ];
    private static readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(90) };

    internal static Pack Get(OcrLanguage language) =>
        All.FirstOrDefault(p => p.Language == language) ?? throw new ArgumentOutOfRangeException(nameof(language));

    internal static string PathFor(string directory, Pack pack) => Path.Combine(directory, pack.Code + ".traineddata");

    internal static bool IsPresent(string directory, Pack pack)
    {
        try { return new FileInfo(PathFor(directory, pack)).Length == pack.Bytes; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static bool IsVerified(string directory, Pack pack)
    {
        if (!IsPresent(directory, pack)) return false;
        try
        {
            using var stream = File.OpenRead(PathFor(directory, pack));
            return Convert.ToHexString(SHA256.HashData(stream)) == pack.Sha256;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static Task InstallAsync(string directory, OcrLanguage language, CancellationToken token) =>
        InstallAsync(directory, language, _http, token);

    internal static async Task InstallAsync(string directory, OcrLanguage language, HttpClient client, CancellationToken token)
    {
        var pack = Get(language);
        token.ThrowIfCancellationRequested();
        if (IsVerified(directory, pack)) return;
        Directory.CreateDirectory(directory);
        var target = PathFor(directory, pack);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            var ct = timeout.Token;
            using var response = await client.GetAsync(
                new Uri($"https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/{SourceCommit}/{pack.Code}.traineddata"),
                HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK ||
                (response.Content.Headers.ContentLength is long len && len != pack.Bytes))
                throw new IOException("Invalid language-pack response.");

            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                var buffer = new byte[65536];
                long total = 0;
                int count;
                while ((count = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) != 0)
                {
                    total += count;
                    if (total > pack.Bytes) throw new IOException("Language pack exceeds expected size.");
                    sha.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
                }
                if (total != pack.Bytes || Convert.ToHexString(sha.GetHashAndReset()) != pack.Sha256)
                    throw new IOException("Language-pack integrity check failed.");
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
