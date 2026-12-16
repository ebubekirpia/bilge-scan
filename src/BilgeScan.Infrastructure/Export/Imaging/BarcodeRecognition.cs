using BilgeScan.Core.Documents;
using ZXing;
using ZXing.Common;

namespace BilgeScan.Infrastructure.Export.Imaging;

internal static class BarcodeRecognition
{
    internal static IReadOnlyList<BarcodeValue> Read(PixelBuffer pixels, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                TryInverted = true,
                PossibleFormats =
                [
                    BarcodeFormat.QR_CODE, BarcodeFormat.DATA_MATRIX, BarcodeFormat.AZTEC, BarcodeFormat.PDF_417,
                    BarcodeFormat.CODE_128, BarcodeFormat.CODE_39, BarcodeFormat.CODE_93,
                    BarcodeFormat.EAN_13, BarcodeFormat.EAN_8, BarcodeFormat.UPC_A, BarcodeFormat.UPC_E,
                    BarcodeFormat.ITF, BarcodeFormat.CODABAR,
                ],
            },
        };
        var gray = PixelOps.ToGray(pixels);
        var source = new RGBLuminanceSource(gray.Data, gray.Width, gray.Height, RGBLuminanceSource.BitmapFormat.Gray8);
        var decoded = reader.DecodeMultiple(source);
        token.ThrowIfCancellationRequested();
        if (decoded is null || decoded.Length == 0)
        {
            var single = reader.Decode(source);
            decoded = single is null ? [] : [single];
        }
        token.ThrowIfCancellationRequested();
        return decoded.Where(r => !string.IsNullOrEmpty(r.Text))
            .Select(r => new BarcodeValue(r.BarcodeFormat.ToString(), r.Text))
            .Distinct().ToArray();
    }
}
