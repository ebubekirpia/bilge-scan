using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using BilgeScan.Core.Documents;
using Microsoft.Win32;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// Windows e-posta bağdaştırıcısı: varsayılan e-posta uygulaması Simple MAPI destekliyorsa (klasik Outlook, Thunderbird,
/// Windows Mail eklentileri vb.) PDF ekli yeni ileti penceresini açar. MAPI desteklemeyen uygulamalarda (ör. bazı yeni nesil
/// uygulamalar) <see cref="DetectClient"/> null döner; sahte başarı gösterilmez. SMTP/parola yoktur.
/// Windows adapter using Simple MAPI (MAPISendMailW); detection reads the registered default client.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsMapiEmailComposer(string tempRoot) : IEmailComposer
{
    private const uint MapiLogonUi = 0x1;
    private const uint MapiDialog = 0x8;
    private const int MapiUserAbort = 1;
    private const int MapiNotSupported = 26;
    private static readonly TimeSpan _staleAge = TimeSpan.FromHours(24);

    private string MailRoot => Path.Combine(tempRoot, "mail");

    public EmailClientInfo? DetectClient()
    {
        try
        {
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using var clients = hive.OpenSubKey(@"SOFTWARE\Clients\Mail");
                var name = clients?.GetValue(null) as string;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                using var client = clients!.OpenSubKey(name);
                // Windows belgesi: "MAPI" = "1" bu istemcinin Simple MAPI desteklediğini bildirir
                var provider = client?.GetValue("DLLPathEx") as string;
                if (IsCompatibleRegistration(name, client?.GetValue("MAPI")?.ToString(),
                        client?.GetValue("DLLPath") as string,
                        provider is not null && File.Exists(Environment.ExpandEnvironmentVariables(provider))))
                {
                    return new EmailClientInfo(name);
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // kayıt defteri okunamadı: uyumlu uygulama varsayılmaz
        }

        return null;
    }

    // Office Click-to-Run may omit the legacy MAPI flag but register a real
    // Outlook provider in DLLPathEx. Do not treat arbitrary mailto apps as MAPI clients.
    internal static bool IsCompatibleRegistration(string name, string? mapiFlag, string? dllPath, bool providerExists)
    {
        if (string.IsNullOrWhiteSpace(dllPath))
        {
            return false;
        }

        return mapiFlag == "1"
            || (mapiFlag is null
                && string.Equals(name, "Microsoft Outlook", StringComparison.OrdinalIgnoreCase)
                && providerExists);
    }

    public string NewAttachmentPath(string fileName)
    {
        var dir = Path.Combine(MailRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, fileName);
    }

    public Task<EmailComposeOutcome> ComposeAsync(string attachmentPath, string subject, string body,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentPath);
        if (DetectClient() is null)
        {
            return Task.FromResult(EmailComposeOutcome.NoClient);
        }

        if (!File.Exists(attachmentPath))
        {
            return Task.FromResult(EmailComposeOutcome.Failed);
        }

        // MAPISendMail bazı istemcilerde pencere kapanana kadar bloke eder: arayüz iş parçacığı bekletilmez
        return Task.Run(() => Send(attachmentPath, subject, body), cancellationToken);
    }

    private static EmailComposeOutcome Send(string attachmentPath, string subject, string body)
    {
        var pathPtr = Marshal.StringToHGlobalUni(attachmentPath);
        var namePtr = Marshal.StringToHGlobalUni(Path.GetFileName(attachmentPath));
        var subjectPtr = Marshal.StringToHGlobalUni(subject);
        var bodyPtr = Marshal.StringToHGlobalUni(body);
        var filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<MapiFileDescW>());
        try
        {
            Marshal.StructureToPtr(new MapiFileDescW { Position = unchecked((uint)-1), PathName = pathPtr, FileName = namePtr },
                filePtr, false);
            var message = new MapiMessageW
            {
                Subject = subjectPtr, NoteText = bodyPtr, FileCount = 1, Files = filePtr,
            };
            var result = MAPISendMailW(IntPtr.Zero, IntPtr.Zero, ref message, MapiLogonUi | MapiDialog, 0);
            return result switch
            {
                0 => EmailComposeOutcome.Opened,
                MapiUserAbort => EmailComposeOutcome.UserAborted,
                MapiNotSupported => EmailComposeOutcome.NotSupported,
                _ => EmailComposeOutcome.Failed,
            };
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return EmailComposeOutcome.NotSupported;
        }
        finally
        {
            Marshal.FreeHGlobal(filePtr);
            Marshal.FreeHGlobal(bodyPtr);
            Marshal.FreeHGlobal(subjectPtr);
            Marshal.FreeHGlobal(namePtr);
            Marshal.FreeHGlobal(pathPtr);
        }
    }

    public Task<bool> OpenWebmailAsync(WebmailProvider provider, string attachmentPath)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!File.Exists(attachmentPath))
        {
            return Task.FromResult(false);
        }

        try
        {
            // önce dosya (kullanıcı sürükleyecek), sonra sayfa: tarayıcı öne gelse de PDF'nin yeri bilinir
            using var reveal = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe")
            {
                Arguments = $"/select,\"{attachmentPath}\"",
                UseShellExecute = false,
            });
            using var page = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(provider.ComposeUrl.AbsoluteUri)
            {
                UseShellExecute = true,
            });
            return Task.FromResult(true);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return Task.FromResult(false);
        }
    }

    public void CleanupStale()
    {
        try
        {
            if (!Directory.Exists(MailRoot))
            {
                return;
            }

            foreach (var dir in Directory.EnumerateDirectories(MailRoot))
            {
                if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) > _staleAge)
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // kullanımdaki bir ek silinemedi: sonraki açılışta yeniden denenir
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MapiFileDescW
    {
        public uint Reserved;
        public uint Flags;
        public uint Position;
        public IntPtr PathName;
        public IntPtr FileName;
        public IntPtr FileType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MapiMessageW
    {
        public uint Reserved;
        public IntPtr Subject;
        public IntPtr NoteText;
        public IntPtr MessageType;
        public IntPtr DateReceived;
        public IntPtr ConversationId;
        public uint Flags;
        public IntPtr Originator;
        public uint RecipCount;
        public IntPtr Recips;
        public uint FileCount;
        public IntPtr Files;
    }

#pragma warning disable SYSLIB1054, CA5392 // yalnızca blittable bağımsız değişkenler; derleme unsafe gerektirmesin
    [DllImport("mapi32.dll", EntryPoint = "MAPISendMailW", ExactSpelling = true)]
    private static extern int MAPISendMailW(IntPtr session, IntPtr uiParam, ref MapiMessageW message, uint flags, uint reserved);
#pragma warning restore SYSLIB1054, CA5392
}
