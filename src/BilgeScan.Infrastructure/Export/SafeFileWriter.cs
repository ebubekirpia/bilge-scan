using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// Güvenli kayıt: çıktı önce hedef klasörde gizli geçici dosyaya yazılır, doğrulanır, sonra hedef tek adımda
/// oluşturulur/değiştirilir (aynı birimde yeniden adlandırma). İptal veya hata olursa geçici dosya silinir; mevcut hedef
/// dosyaya dokunulmaz ve yarım çıktı başarılı sayılmaz (D-056).
/// Safe write: temp file in the target folder → verify → single-step create/replace; failures never touch the target.
/// </summary>
public static class SafeFileWriter
{
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;
    private const int ErrorHandleDiskFull = 39;
    private const int ErrorDiskFull = 112;

    /// <summary>Hedef klasörde benzersiz geçici dosya adı / unique temp name next to the target.</summary>
    public static string TempPathFor(string targetPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(targetPath)) ?? ".";
        return Path.Combine(dir, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.bilgescan-tmp");
    }

    public static async Task WriteAsync(string targetPath, Func<string, Task> writeTemp, Action<string> verify,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        ArgumentNullException.ThrowIfNull(writeTemp);
        ArgumentNullException.ThrowIfNull(verify);
        var temp = TempPathFor(targetPath);
        try
        {
            await writeTemp(temp).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            verify(temp);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, targetPath, overwrite: true);
        }
        catch (Exception ex) when (ex is not ExportFailedException)
        {
            TryDelete(temp);
            throw Map(ex);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>Sistem hatasını kullanıcıya anlaşılır türe çevirir / maps exceptions to user-facing kinds.</summary>
    public static ExportFailedException Map(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var kind = ex switch
        {
            ExportFailedException failed => failed.Kind,
            OperationCanceledException => ExportErrorKind.Cancelled,
            OutOfMemoryException => ExportErrorKind.OutOfMemory,
            UnauthorizedAccessException => ExportErrorKind.AccessDenied,
            DirectoryNotFoundException => ExportErrorKind.PathNotFound,
            FileNotFoundException => ExportErrorKind.SourceMissing,
            IOException io when (io.HResult & 0xFFFF) is ErrorDiskFull or ErrorHandleDiskFull => ExportErrorKind.DiskFull,
            IOException io when (io.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation => ExportErrorKind.FileInUse,
            _ => ExportErrorKind.Unknown,
        };
        return ex as ExportFailedException ?? new ExportFailedException(kind, ex);
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // En kötü durumda gizli geçici dosya kalır; hedef dosya etkilenmez / worst case a hidden temp remains
        }
    }
}
