using BilgeScan.Core.Documents;

namespace BilgeScan.Tests.Documents;

/// <summary>
/// P019C: yerel tablo çıkarımı — yalnızca var olan OCR sözcük kutusu geometrisine bakar, OCR'ı tekrar çalıştırmaz.
/// Sentetik geometriyle: yinelenen sütunlar, boş hücreler, çok sözcüklü hücreler, davet/fatura benzeri iki sütun ve
/// belirsiz/düz yazı reddi. Local table inference tested with synthetic word-box geometry only (no real Tesseract).
/// </summary>
public class TableRecognitionTests
{
    private static OcrWord Word(string text, int x, int y, int width, int height = 30) => new(text, x, y, width, height);

    [Fact]
    public void Empty_page_is_reported_as_empty_not_a_table()
    {
        var result = TableRecognizer.Recognize(new OcrPageResult(1000, 1000, []));
        Assert.Equal(TableRecognitionStatus.Empty, result.Status);
        Assert.Null(result.Rows);
    }

    [Fact]
    public void Recognizes_a_table_with_recurring_columns_and_an_empty_cell()
    {
        // Üç sütun, dört satır; dördüncü satırda orta sütun boş / three columns, four rows; row 4 has an empty middle cell.
        var page = new OcrPageResult(1000, 1000,
        [
            Word("Ad", 10, 10, 80), Word("Şehir", 160, 10, 80), Word("Tutar", 310, 10, 80),
            Word("Ayşe", 10, 110, 80), Word("Konya", 160, 110, 80), Word("150", 310, 110, 80),
            Word("Can", 10, 210, 80), Word("Van", 160, 210, 80), Word("200", 310, 210, 80),
            Word("Deniz", 10, 310, 80), Word("50", 310, 310, 80),
        ]);

        var result = TableRecognizer.Recognize(page);

        Assert.Equal(TableRecognitionStatus.Recognized, result.Status);
        var rows = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyList<string>>>(result.Rows);
        Assert.Equal(4, rows.Count);
        Assert.All(rows, row => Assert.Equal(3, row.Count));
        Assert.Equal(["Ad", "Şehir", "Tutar"], rows[0]);
        Assert.Equal(["Ayşe", "Konya", "150"], rows[1]);
        Assert.Equal(["Deniz", string.Empty, "50"], rows[3]); // boş hücre / empty cell
    }

    [Fact]
    public void Merges_close_words_in_the_same_cell_and_keeps_turkish_characters()
    {
        var page = new OcrPageResult(1000, 1000,
        [
            Word("Başlık", 10, 10, 80), Word("Değer", 160, 10, 80),
            Word("Çığ", 10, 110, 50), Word("üstü", 65, 110, 50), Word("Göğüs", 160, 110, 80),
            Word("İkinci", 10, 210, 60), Word("satır", 75, 210, 60), Word("Şöyle", 160, 210, 80),
        ]);

        var result = TableRecognizer.Recognize(page);

        Assert.Equal(TableRecognitionStatus.Recognized, result.Status);
        var rows = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyList<string>>>(result.Rows);
        Assert.Equal("Çığ üstü", rows[1][0]);
        Assert.Equal("Göğüs", rows[1][1]);
        Assert.Equal("İkinci satır", rows[2][0]);
    }

    [Fact]
    public void Recognizes_an_invoice_like_two_column_label_value_layout()
    {
        var page = new OcrPageResult(1000, 1000,
        [
            Word("Fatura No:", 10, 10, 120), Word("2026-00145", 220, 10, 120),
            Word("Tarih:", 10, 70, 120), Word("14.12.2026", 220, 70, 120),
            Word("Müşteri:", 10, 130, 120), Word("Örnek A.Ş.", 220, 130, 120),
            Word("Toplam:", 10, 190, 120), Word("1.234,56", 220, 190, 120),
        ]);

        var result = TableRecognizer.Recognize(page);

        Assert.Equal(TableRecognitionStatus.Recognized, result.Status);
        var rows = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyList<string>>>(result.Rows);
        Assert.Equal(4, rows.Count);
        Assert.All(rows, row => Assert.Equal(2, row.Count));
        Assert.Equal("1.234,56", rows[3][1]); // ondalık noktalama korunur / decimal punctuation preserved
    }

    [Fact]
    public void Plain_prose_with_no_recurring_columns_is_not_dumped_as_a_fake_table()
    {
        // Doğal, küçük boşluklu düz yazı: büyük/yinelenen bir sütun boşluğu yok / natural prose, no large recurring gap.
        var page = new OcrPageResult(1000, 1000,
        [
            Word("Bu", 10, 10, 30), Word("basit", 48, 10, 60), Word("bir", 116, 10, 40), Word("cümledir.", 164, 10, 100),
            Word("İkinci", 10, 60, 70), Word("satır", 88, 60, 60), Word("burada", 156, 60, 80), Word("devam", 244, 60, 70), Word("eder.", 322, 60, 50),
            Word("Üçüncü", 10, 110, 80), Word("satır", 98, 110, 60), Word("da", 166, 110, 30), Word("benzer.", 204, 110, 90),
        ]);

        var result = TableRecognizer.Recognize(page);

        Assert.Equal(TableRecognitionStatus.NoColumns, result.Status);
        Assert.Null(result.Rows);
    }

    [Fact]
    public void Single_word_lines_are_not_treated_as_a_table()
    {
        var page = new OcrPageResult(1000, 1000,
        [
            Word("Başlık", 10, 10, 120),
            Word("Alt başlık", 10, 70, 150),
        ]);

        var result = TableRecognizer.Recognize(page);

        Assert.Equal(TableRecognitionStatus.NoColumns, result.Status);
        Assert.Null(result.Rows);
    }

    [Fact]
    public void Merged_or_straddling_cells_are_reported_as_ambiguous_not_guessed()
    {
        var page = new OcrPageResult(1000, 1000,
        [
            // İki "normal" satır: sütun sınırlarını kurar (125, 275) / two normal rows establish boundaries (125, 275).
            Word("Ad", 10, 10, 80), Word("Şehir", 160, 10, 80), Word("Tutar", 310, 10, 80),
            Word("Ayşe", 10, 110, 80), Word("Konya", 160, 110, 80), Word("150", 310, 110, 80),
            // İki satırda, "Şehir" ve "Tutar" sütunlarını kapsayan geniş bir birleşik hücre / two rows with one wide
            // merged cell spanning across where the "Şehir" and "Tutar" columns would be.
            Word("Can", 10, 210, 80), Word("Van 200 (birleşik)", 140, 210, 250),
            Word("Deniz", 10, 310, 80), Word("Mersin 50 (birleşik)", 140, 310, 250),
        ]);

        var result = TableRecognizer.Recognize(page);

        Assert.Equal(TableRecognitionStatus.Ambiguous, result.Status);
        Assert.Null(result.Rows);
    }
}
