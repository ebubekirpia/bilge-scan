namespace BilgeScan.Core.Documents;

/// <summary>Untrusted decoded content. Never execute or automatically open it.</summary>
public sealed record BarcodeValue(string Format, string Text);
