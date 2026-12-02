using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Services;

/// <summary>
/// 100% local, zero-cloud toolkit for PDF, Office (Word/Excel/PowerPoint), Images, ZIP, and AI Document extraction.
/// Uses built-in WinRT Windows.Data.Pdf + Windows.Media.Ocr + OpenXML ZipArchive — zero external library bloat.
/// </summary>
public static class OfficeToolsService
{
    public sealed record ToolDef(
        string Id,
        string Category, // "convert", "pdf", "office", "ai", "screen"
        string Icon,
        string Title,
        string Subtitle,
        string AccentHex);

    public static readonly ToolDef[] Catalog =
    [
        // Chuyển đổi (6)
        new("to-pdf", "convert", "\uEA90", "Sang PDF", "Word, Excel, PowerPoint, TXT", "#60A5FA"),
        new("img-to-pdf", "convert", "\uEB9F", "Ảnh sang PDF", "JPG, PNG, WebP… thành 1 PDF", "#38BDF8"),
        new("pdf-to-img", "convert", "\uE8B9", "PDF sang ảnh", "Xuất từng trang ra PNG sắc nét", "#34D399"),
        new("pdf-to-word", "convert", "\uE8A5", "PDF sang Word", "Chuyển sang .docx / trích xuất chữ", "#818CF8"),
        new("img-convert", "convert", "\uE91B", "Đổi định dạng ảnh", "PNG, WebP, BMP sang JPG / PNG", "#F472B6"),
        new("img-compress", "convert", "\uE73F", "Nén ảnh", "Giảm dung lượng JPG, PNG nhanh", "#FBBF24"),

        // PDF (6)
        new("pdf-view", "pdf", "\uE7B3", "Xem tài liệu", "Mở đọc nhanh PDF, Office, ảnh", "#60A5FA"),
        new("pdf-merge", "pdf", "\uEA37", "Gộp PDF", "Ghép nhiều file PDF thành một", "#A855F7"),
        new("pdf-split", "pdf", "\uE8C6", "Tách PDF", "Tách từng trang thành PDF riêng", "#EC4899"),
        new("pdf-compress", "pdf", "\uE740", "Nén PDF", "Làm nhỏ dung lượng file PDF", "#14B8A6"),
        new("zip-pack", "pdf", "\uF012", "Nén thành ZIP", "Đóng gói nhiều file vào 1 .zip", "#F59E0B"),
        new("zip-unpack", "pdf", "\uE8DE", "Giải nén ZIP", "Bung nhanh file .zip ra thư mục", "#10B981"),

        // Văn phòng & AI (3)
        new("excel-merge", "office", "\uE80A", "Gộp Excel / CSV", "xls, xlsx, csv thành một file", "#22C55E"),
        new("word-merge", "office", "\uE8A5", "Gộp Word / Văn bản", "docx, txt, md thành một tài liệu", "#3B82F6"),
        new("ai-doc", "office", "\uE99A", "AI đọc PDF / PPT / Word", "Đọc slide PPT, PDF, Word gửi Agent", "#C084FC"),

        // Tiện ích màn hình (4)
        new("qr", "screen", "\uED14", "Quét mã QR", "Đọc nhanh mã QR trên màn hình", "#4ADE80"),
        new("ocr", "screen", "\uE8D2", "Trích xuất chữ OCR", "Chọn vùng màn hình để lấy chữ", "#38BDF8"),
        new("picker", "screen", "\uEF3C", "Lấy mã màu", "Chấm màu bất kỳ điểm nào", "#FB7185"),
        new("cleantext", "screen", "\uE75C", "Làm sạch chữ", "Xoá định dạng rác trong Clipboard", "#A78BFA"),
    ];

    public static string ResolveOutputDir(string sourceFilePath)
    {
        var custom = Settings.Current.ToolsOutputFolder;
        if (!string.IsNullOrWhiteSpace(custom))
        {
            try
            {
                Directory.CreateDirectory(custom);
                return custom;
            }
            catch { }
        }
        return Path.GetDirectoryName(sourceFilePath)
            ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
    }

    public static void RecordRecent(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var s = Settings.Current;
        s.RecentToolFiles.RemoveAll(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
        s.RecentToolFiles.Insert(0, path);
        if (s.RecentToolFiles.Count > 10) s.RecentToolFiles.RemoveRange(10, s.RecentToolFiles.Count - 10);
        s.Save();
    }

    public static void WriteImagesToPdf(IReadOnlyList<string> imagePaths, string outPath, int jpegQuality = 88, int maxWidth = 2200)
    {
        var pages = new List<(byte[] Jpeg, int W, int H)>();
        foreach (var path in imagePaths)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            if (maxWidth > 0) bmp.DecodePixelWidth = maxWidth;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();

            var enc = new JpegBitmapEncoder { QualityLevel = Math.Clamp(jpegQuality, 35, 95) };
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            pages.Add((ms.ToArray(), bmp.PixelWidth, bmp.PixelHeight));
        }
        WriteJpegPagesToPdf(pages, outPath);
    }

    public static void WriteJpegPagesToPdf(IReadOnlyList<(byte[] Jpeg, int W, int H)> pages, string outPath)
    {
        using var fs = File.Create(outPath);
        using var bw = new BinaryWriter(fs, Encoding.ASCII);
        var offsets = new List<long>();

        void WriteStr(string s) => bw.Write(Encoding.ASCII.GetBytes(s));
        int StartObj() { offsets.Add(fs.Position); int id = offsets.Count; WriteStr($"{id} 0 obj\n"); return id; }

        WriteStr("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");
        int catalogId = StartObj();
        WriteStr("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        int pagesId = StartObj();
        var kids = new StringBuilder();
        for (int i = 0; i < pages.Count; i++) kids.Append($"{3 + i * 3 + 2} 0 R ");
        WriteStr($"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>\nendobj\n");

        for (int i = 0; i < pages.Count; i++)
        {
            var (jpg, w, h) = pages[i];
            double ptW = 595.0;
            double ptH = Math.Max(100.0, ptW * h / Math.Max(1, w));

            int imgObj = StartObj();
            WriteStr($"<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpg.Length} >>\nstream\n");
            bw.Write(jpg);
            WriteStr("\nendstream\nendobj\n");

            string contentStream = $"q {ptW:0.##} 0 0 {ptH:0.##} 0 0 cm /Im{i} Do Q\n";
            int contObj = StartObj();
            WriteStr($"<< /Length {contentStream.Length} >>\nstream\n{contentStream}endstream\nendobj\n");

            StartObj();
            WriteStr($"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {ptW:0.##} {ptH:0.##}] /Resources << /XObject << /Im{i} {imgObj} 0 R >> >> /Contents {contObj} 0 R >>\nendobj\n");
        }

        long xrefPos = fs.Position;
        WriteStr($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var off in offsets) WriteStr($"{off:D10} 00000 n \n");
        WriteStr($"trailer\n<< /Size {offsets.Count + 1} /Root {catalogId} 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
    }

    public static async Task<string> PdfToImagesAsync(string pdfPath)
    {
        var outDir = Path.Combine(ResolveOutputDir(pdfPath), $"{Path.GetFileNameWithoutExtension(pdfPath)}_anh");
        Directory.CreateDirectory(outDir);

        try
        {
            await using var fs = File.OpenRead(pdfPath);
            var doc = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(fs.AsRandomAccessStream());
            for (uint i = 0; i < doc.PageCount; i++)
            {
                using var page = doc.GetPage(i);
                using var mem = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                var opts = new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(1200, page.Size.Width * 2.0) };
                await page.RenderToStreamAsync(mem, opts);
                mem.Seek(0);
                var outPng = Path.Combine(outDir, $"trang_{i + 1:D3}.png");
                using var memRead = mem.AsStreamForRead();
                await using var outFs = File.Create(outPng);
                await memRead.CopyToAsync(outFs);
            }
            return outDir;
        }
        finally
        {
            ReleaseBatchMemory();
        }
    }

    private static async Task<List<(byte[] Jpeg, int W, int H)>> RenderPdfToJpegPagesAsync(string pdfPath, double scale = 2.0, int quality = 86)
    {
        var result = new List<(byte[] Jpeg, int W, int H)>();
        await using var fs = File.OpenRead(pdfPath);
        var doc = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(fs.AsRandomAccessStream());
        for (uint i = 0; i < doc.PageCount; i++)
        {
            using var page = doc.GetPage(i);
            using var mem = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var opts = new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)Math.Clamp(page.Size.Width * scale, 800, 1800) };
            await page.RenderToStreamAsync(mem, opts);
            mem.Seek(0);

            using var memRead = mem.AsStreamForRead();
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = memRead;
            bmp.EndInit();
            bmp.Freeze();

            var enc = new JpegBitmapEncoder { QualityLevel = quality };
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var outMs = new MemoryStream();
            enc.Save(outMs);
            result.Add((outMs.ToArray(), bmp.PixelWidth, bmp.PixelHeight));
        }
        return result;
    }

    public static async Task<string> MergePdfsAsync(IReadOnlyList<string> pdfPaths)
    {
        var dir = ResolveOutputDir(pdfPaths[0]);
        var outPdf = Path.Combine(dir, $"liuxinh_gop_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
        try
        {
            var allPages = new List<(byte[] Jpeg, int W, int H)>();
            foreach (var p in pdfPaths)
            {
                var pages = await RenderPdfToJpegPagesAsync(p, scale: 2.0, quality: 86);
                allPages.AddRange(pages);
            }
            await Task.Run(() => WriteJpegPagesToPdf(allPages, outPdf));
            return outPdf;
        }
        finally
        {
            ReleaseBatchMemory();
        }
    }

    private static void ReleaseBatchMemory()
    {
        try
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Optimized, false);
        }
        catch { }
    }

    public static async Task<string> SplitPdfAsync(string pdfPath)
    {
        var outDir = Path.Combine(ResolveOutputDir(pdfPath), $"{Path.GetFileNameWithoutExtension(pdfPath)}_tach");
        Directory.CreateDirectory(outDir);
        var pages = await RenderPdfToJpegPagesAsync(pdfPath, scale: 2.0, quality: 88);
        await Task.Run(() =>
        {
            for (int i = 0; i < pages.Count; i++)
            {
                var pOut = Path.Combine(outDir, $"trang_{i + 1:D3}.pdf");
                WriteJpegPagesToPdf([pages[i]], pOut);
            }
        });
        return outDir;
    }

    public static async Task<string> CompressPdfAsync(string pdfPath)
    {
        var outPdf = Path.Combine(ResolveOutputDir(pdfPath), $"{Path.GetFileNameWithoutExtension(pdfPath)}_nen.pdf");
        var pages = await RenderPdfToJpegPagesAsync(pdfPath, scale: 1.35, quality: 68);
        await Task.Run(() => WriteJpegPagesToPdf(pages, outPdf));
        return outPdf;
    }

    public static async Task<string> ConvertOfficeToPdfAsync(string inputPath)
    {
        var ext = Path.GetExtension(inputPath).ToLowerInvariant();
        var outDir = ResolveOutputDir(inputPath);
        var outPdf = Path.Combine(outDir, $"{Path.GetFileNameWithoutExtension(inputPath)}.pdf");
        if (File.Exists(outPdf)) outPdf = Path.Combine(outDir, $"{Path.GetFileNameWithoutExtension(inputPath)}_{DateTime.Now:HHmmss}.pdf");

        if (ext is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp")
        {
            await Task.Run(() => WriteImagesToPdf([inputPath], outPdf));
            return outPdf;
        }

        // Try Microsoft Office COM automation via PowerShell for .doc/.docx/.xls/.xlsx/.ppt/.pptx
        string script = ext switch
        {
            ".doc" or ".docx" or ".rtf" or ".txt" =>
                $"$w = New-Object -ComObject Word.Application; $w.Visible = $false; try {{ $d = $w.Documents.Open('{EscapePs(inputPath)}', $false, $true); $d.SaveAs([ref]'{EscapePs(outPdf)}', [ref]17); $d.Close($false) }} finally {{ $w.Quit() }}",
            ".xls" or ".xlsx" or ".csv" =>
                $"$e = New-Object -ComObject Excel.Application; $e.Visible = $false; $e.DisplayAlerts = $false; try {{ $wb = $e.Workbooks.Open('{EscapePs(inputPath)}'); $wb.ExportAsFixedFormat(0, '{EscapePs(outPdf)}'); $wb.Close($false) }} finally {{ $e.Quit() }}",
            ".ppt" or ".pptx" =>
                $"$p = New-Object -ComObject PowerPoint.Application; try {{ $pr = $p.Presentations.Open('{EscapePs(inputPath)}', -1, 0, 0); $pr.SaveAs('{EscapePs(outPdf)}', 32); $pr.Close() }} finally {{ $p.Quit() }}",
            _ => ""
        };

        if (!string.IsNullOrEmpty(script))
        {
            bool ok = await RunPsAsync(script);
            if (ok && File.Exists(outPdf)) return outPdf;
        }
        throw new InvalidOperationException(L.T("Máy cần cài Microsoft Office (Word/Excel/PowerPoint) để chuyển định dạng Office sang PDF offline."));
    }

    public static async Task<string> PdfToWordOrTextAsync(string pdfPath)
    {
        var outDir = ResolveOutputDir(pdfPath);
        var outDocx = Path.Combine(outDir, $"{Path.GetFileNameWithoutExtension(pdfPath)}.docx");
        string script = $"$w = New-Object -ComObject Word.Application; $w.Visible = $false; $w.DisplayAlerts = 0; try {{ $d = $w.Documents.Open('{EscapePs(pdfPath)}', $false, $true); $d.SaveAs([ref]'{EscapePs(outDocx)}', [ref]16); $d.Close($false) }} finally {{ $w.Quit() }}";
        if (await RunPsAsync(script) && File.Exists(outDocx)) return outDocx;

        // Fallback: OCR all PDF pages via Windows.Media.Ocr into a clean .txt document!
        var text = await ExtractDocumentTextAsync(pdfPath);
        var outTxt = Path.Combine(outDir, $"{Path.GetFileNameWithoutExtension(pdfPath)}_text.txt");
        await File.WriteAllTextAsync(outTxt, text, Encoding.UTF8);
        return outTxt;
    }

    /// <summary>
    /// Extracts readable text from PDF (via WinRT OCR), PowerPoint (.pptx slides XML), Word (.docx XML), or TXT/CSV/MD
    /// so AI features can analyze slides, PDFs, and documents 100% locally.
    /// </summary>
    public static async Task<string> ExtractDocumentTextAsync(string filePath, int maxChars = 18000)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var sb = new StringBuilder();

        if (ext == ".pptx")
        {
            using var zip = ZipFile.OpenRead(filePath);
            var slides = zip.Entries
                .Where(e => e.FullName.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.FullName.Length).ThenBy(e => e.FullName)
                .ToList();
            int idx = 1;
            foreach (var s in slides)
            {
                using var sr = new StreamReader(s.Open(), Encoding.UTF8);
                var xml = await sr.ReadToEndAsync();
                var texts = Regex.Matches(xml, @"<a:t[^>]*>(.*?)</a:t>")
                    .Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value))
                    .Where(t => !string.IsNullOrWhiteSpace(t));
                sb.AppendLine($"--- Slide {idx++} ---");
                sb.AppendLine(string.Join(" ", texts));
                if (sb.Length >= maxChars) break;
            }
            ReleaseBatchMemory();
        }
        else if (ext == ".docx")
        {
            using var zip = ZipFile.OpenRead(filePath);
            var docEntry = zip.GetEntry("word/document.xml");
            if (docEntry != null)
            {
                using var sr = new StreamReader(docEntry.Open(), Encoding.UTF8);
                var xml = await sr.ReadToEndAsync();
                xml = xml.Replace("</w:p>", "\n");
                var plain = Regex.Replace(xml, "<[^>]+>", "");
                sb.Append(System.Net.WebUtility.HtmlDecode(plain));
            }
        }
        else if (ext == ".pdf")
        {
            var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages()
                      ?? Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
            await using var fs = File.OpenRead(filePath);
            var doc = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(fs.AsRandomAccessStream());
            uint maxPages = Math.Min(doc.PageCount, 15u);
            for (uint i = 0; i < maxPages; i++)
            {
                using var page = doc.GetPage(i);
                using var mem = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await page.RenderToStreamAsync(mem, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = 1400 });
                mem.Seek(0);
                var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(mem);
                using var softBmp = await decoder.GetSoftwareBitmapAsync();
                if (engine != null)
                {
                    var ocr = await engine.RecognizeAsync(softBmp);
                    sb.AppendLine($"--- Trang {i + 1} ---");
                    sb.AppendLine(ocr.Text);
                }
                if (sb.Length >= maxChars) break;
            }
            ReleaseBatchMemory();
        }
        else
        {
            sb.Append(await File.ReadAllTextAsync(filePath, Encoding.UTF8));
        }

        if (sb.Length > maxChars) sb.Length = maxChars;
        return sb.ToString().Trim();
    }

    private static string EscapePs(string s) => s.Replace("'", "''");

    private static async Task<bool> RunPsAsync(string command)
    {
        try
        {
            var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{command.Replace("\"", "\\\"")}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            await p.WaitForExitAsync();
            return p.ExitCode == 0;
        }
        catch { return false; }
    }
}
