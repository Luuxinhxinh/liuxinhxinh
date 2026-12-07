using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Services;

public sealed class CustomPetModel
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "Pet của tôi";
    public string ImageFile { get; set; } = "";
    /// <summary>"whole" (single sprite) or "split" (head + body articulated separately).</summary>
    public string RigMode { get; set; } = "whole";
    public double HeadSplitRatio { get; set; } = 0.54;
    /// <summary>"none", "round", "bean", "cat".</summary>
    public string EyeStyle { get; set; } = "none";
    public bool MouthReactive { get; set; }
    public double EyeOffsetX { get; set; }
    public double EyeOffsetY { get; set; } = -0.06;
    public double EyeSpacing { get; set; } = 0.24;
    public double EyeScale { get; set; } = 1.0;
    public double MouthOffsetY { get; set; } = 0.16;
    /// <summary>"none", "crown", "catears", "bunnyears", "bow", "halo", "blush".</summary>
    public string Accessory { get; set; } = "none";
    public string AccessoryColor { get; set; } = "#FBBF24";
    /// <summary>"bouncy", "float", "bass".</summary>
    public string MotionStyle { get; set; } = "bouncy";
}

public static class CustomPetStore
{
    public const string Prefix = "custom:";

    public static string PetsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DynamicIsland", "pets");

    private static readonly Dictionary<string, BitmapSource> _cache = [];
    private static readonly Dictionary<string, (BitmapSource Head, BitmapSource Body, double Ratio)> _splitCache = [];

    public static bool IsCustomKind(string? kind) =>
        !string.IsNullOrEmpty(kind) && kind.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    public static string ExtractId(string kind) =>
        IsCustomKind(kind) ? kind[Prefix.Length..] : kind;

    public static CustomPetModel? Find(string? kindOrId)
    {
        if (string.IsNullOrEmpty(kindOrId)) return null;
        string id = ExtractId(kindOrId);
        return Settings.Current.CustomPets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public static void Invalidate(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return;
        _cache.Remove(fileName);
        _splitCache.Remove(fileName);
    }

    public static BitmapSource? GetBitmap(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return null;
        if (_cache.TryGetValue(fileName, out var cached)) return cached;

        var path = Path.Combine(PetsFolder, fileName);
        if (!File.Exists(path)) return null;
        try
        {
            var bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.DecodePixelWidth = 160;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            _cache[fileName] = bi;
            return bi;
        }
        catch (Exception ex)
        {
            Log.Write("custom-pet load: " + ex.Message);
            return null;
        }
    }

    public static (BitmapSource? Head, BitmapSource? Body) GetSplitBitmaps(string fileName, double headRatio)
    {
        headRatio = Math.Clamp(headRatio, 0.30, 0.75);
        if (_splitCache.TryGetValue(fileName, out var cached) && Math.Abs(cached.Ratio - headRatio) < 0.005)
            return (cached.Head, cached.Body);

        var full = GetBitmap(fileName);
        if (full == null) return (null, null);

        int pw = full.PixelWidth, ph = full.PixelHeight;
        if (pw < 8 || ph < 8) return (full, null);

        int splitY = Math.Clamp((int)Math.Round(ph * headRatio), 2, ph - 2);
        var head = new CroppedBitmap(full, new Int32Rect(0, 0, pw, splitY));
        head.Freeze();
        var body = new CroppedBitmap(full, new Int32Rect(0, splitY, pw, ph - splitY));
        body.Freeze();
        _splitCache[fileName] = (head, body, headRatio);
        return (head, body);
    }

    public static void SavePetBitmap(string fileName, BitmapSource bmp)
    {
        Directory.CreateDirectory(PetsFolder);
        var path = Path.Combine(PetsFolder, fileName);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var fs = File.Create(path))
            enc.Save(fs);
        Invalidate(fileName);
    }

    public static void DeletePet(CustomPetModel model)
    {
        Settings.Current.CustomPets.RemoveAll(p => string.Equals(p.Id, model.Id, StringComparison.OrdinalIgnoreCase));
        if (string.Equals(Settings.Current.Character, Prefix + model.Id, StringComparison.OrdinalIgnoreCase))
            Settings.Current.Character = "koala";
        Settings.Current.Save();

        Invalidate(model.ImageFile);
        try
        {
            var path = Path.Combine(PetsFolder, model.ImageFile);
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    public static BitmapSource? LoadSourceFile(string path)
    {
        if (!File.Exists(path)) return null;
        var bytes = File.ReadAllBytes(path);
        using var ms = new MemoryStream(bytes);
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.DecodePixelWidth = 640;
        bi.StreamSource = ms;
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    /// <summary>
    /// Renders zoomed/panned crop into 256x256 BGRA32, runs flood-fill background removal with soft edge feathering,
    /// applies cutout/circle/rounded mask, and auto-centers into a clean sprite.
    /// </summary>
    public static BitmapSource ProcessCutout(
        BitmapSource source,
        bool autoRemoveBg,
        int tolerance,
        string cropShape,
        double zoom,
        double panX,
        double panY)
    {
        const int Size = 256;
        zoom = Math.Clamp(zoom, 0.8, 2.8);
        panX = Math.Clamp(panX, -0.6, 0.6);
        panY = Math.Clamp(panY, -0.6, 0.6);

        // Step 1: Draw source centered + zoomed/panned onto a 256x256 surface
        double sw = Math.Max(1, source.PixelWidth);
        double sh = Math.Max(1, source.PixelHeight);
        double baseScale = Math.Min(Size / sw, Size / sh) * zoom;
        double drawW = sw * baseScale;
        double drawH = sh * baseScale;
        double drawX = (Size - drawW) * 0.5 + panX * Size;
        double drawY = (Size - drawH) * 0.5 + panY * Size;

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(source, new Rect(drawX, drawY, drawW, drawH));
        }
        var rtb = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);

        // Convert to non-premultiplied Bgra32 for clean pixel-level alpha editing
        var bgra = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
        int stride = Size * 4;
        var px = new byte[Size * stride];
        bgra.CopyPixels(px, stride, 0);

        // Bounds of the drawn image inside the 256x256 stage (excluding transparent letterbox padding)
        int imgX0 = Math.Clamp((int)Math.Floor(drawX), 0, Size - 2);
        int imgY0 = Math.Clamp((int)Math.Floor(drawY), 0, Size - 2);
        int imgX1 = Math.Clamp((int)Math.Ceiling(drawX + drawW) - 1, imgX0 + 1, Size - 1);
        int imgY1 = Math.Clamp((int)Math.Ceiling(drawY + drawH) - 1, imgY0 + 1, Size - 1);

        // Step 2: Check slightly inset from outer edge so 1px transparent edge doesn't skip cutout detection
        int chkX0 = Math.Min(imgX1, imgX0 + 2), chkX1 = Math.Max(imgX0, imgX1 - 2);
        int chkY0 = Math.Min(imgY1, imgY0 + 2), chkY1 = Math.Max(imgY0, imgY1 - 2);
        int borderTotal = 0, borderTrans = 0;
        for (int x = chkX0; x <= chkX1; x++)
        {
            CheckBorderAlpha(x, chkY0);
            CheckBorderAlpha(x, chkY1);
        }
        for (int y = chkY0; y <= chkY1; y++)
        {
            CheckBorderAlpha(chkX0, y);
            CheckBorderAlpha(chkX1, y);
        }
        void CheckBorderAlpha(int x, int y)
        {
            borderTotal++;
            if (px[(y * Size + x) * 4 + 3] < 24) borderTrans++;
        }
        bool alreadyCutout = borderTotal > 0 && borderTrans > borderTotal * 0.55;

        // Step 3: Flood-fill background removal from actual image perimeter when enabled and not already transparent
        if (autoRemoveBg && !alreadyCutout && tolerance > 0)
        {
            RemoveBorderBackground(px, Size, Size, imgX0, imgY0, imgX1, imgY1, tolerance);
            if (cropShape == "cutout")
                RemoveEdgeFrameSpecks(px, Size, Size, imgX0, imgY0, imgX1, imgY1);
        }

        // Step 4: Crop shape mask or auto-trim cutout centering
        if (cropShape == "circle")
        {
            double cx = (Size - 1) * 0.5, cy = (Size - 1) * 0.5, rad = Size * 0.47;
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    if (d > rad + 1.5) px[(y * Size + x) * 4 + 3] = 0;
                    else if (d > rad - 1.0)
                    {
                        double f = Math.Clamp((rad + 1.5 - d) / 2.5, 0, 1);
                        int idx = (y * Size + x) * 4 + 3;
                        px[idx] = (byte)Math.Round(px[idx] * f);
                    }
                }
            }
        }
        else if (cropShape == "rounded")
        {
            double min = 6, max = Size - 7, rr = 54;
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    double dx = x < min + rr ? (min + rr - x) : x > max - rr ? (x - (max - rr)) : 0;
                    double dy = y < min + rr ? (min + rr - y) : y > max - rr ? (y - (max - rr)) : 0;
                    double d = Math.Sqrt(dx * dx + dy * dy);
                    if (dx > 0 && dy > 0)
                    {
                        if (d > rr + 1.5) px[(y * Size + x) * 4 + 3] = 0;
                        else if (d > rr - 1.0)
                        {
                            int idx = (y * Size + x) * 4 + 3;
                            px[idx] = (byte)Math.Round(px[idx] * Math.Clamp((rr + 1.5 - d) / 2.5, 0, 1));
                        }
                    }
                    else if (x < min || x > max || y < min || y > max)
                    {
                        px[(y * Size + x) * 4 + 3] = 0;
                    }
                }
            }
        }

        var wb = new WriteableBitmap(Size, Size, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, Size, Size), px, stride, 0);

        // For default "cutout" crop, auto-fit non-transparent subject tightly into 256x256 with clean padding
        if (cropShape == "cutout" && Math.Abs(zoom - 1.0) < 0.02 && Math.Abs(panX) < 0.01 && Math.Abs(panY) < 0.01)
        {
            var fitted = AutoFitNonTransparent(wb, px, Size, paddingPx: 10);
            fitted.Freeze();
            return fitted;
        }

        wb.Freeze();
        return wb;
    }

    public static (bool AutoRemoveBg, string CropShape) SuggestCutoutDefaults(BitmapSource source)
    {
        try
        {
            const int S = 64;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
                dc.DrawImage(source, new Rect(0, 0, S, S));
            var rtb = new RenderTargetBitmap(S, S, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var bgra = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
            var px = new byte[S * S * 4];
            bgra.CopyPixels(px, S * 4, 0);

            int trans = 0, border = 0;
            for (int i = 0; i < S; i++)
            {
                border += 4;
                if (px[(i) * 4 + 3] < 24) trans++;
                if (px[((S - 1) * S + i) * 4 + 3] < 24) trans++;
                if (px[(i * S) * 4 + 3] < 24) trans++;
                if (px[(i * S + S - 1) * 4 + 3] < 24) trans++;
            }
            if (trans > border * 0.35) return (false, "cutout");

            (double R, double G, double B, double Spread) SamplePatch(int cx, int cy)
            {
                double sr = 0, sg = 0, sb = 0;
                int cnt = 0;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int x = Math.Clamp(cx + dx, 0, S - 1), y = Math.Clamp(cy + dy, 0, S - 1);
                        int p = (y * S + x) * 4;
                        sr += px[p + 2]; sg += px[p + 1]; sb += px[p];
                        cnt++;
                    }
                double ar = sr / cnt, ag = sg / cnt, ab = sb / cnt, sp = 0;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int x = Math.Clamp(cx + dx, 0, S - 1), y = Math.Clamp(cy + dy, 0, S - 1);
                        int p = (y * S + x) * 4;
                        sp += Math.Abs(px[p + 2] - ar) + Math.Abs(px[p + 1] - ag) + Math.Abs(px[p] - ab);
                    }
                return (ar, ag, ab, sp / cnt);
            }

            static double Dist((double R, double G, double B, double _) a, (double R, double G, double B, double _) b) =>
                Math.Sqrt((a.R - b.R) * (a.R - b.R) + (a.G - b.G) * (a.G - b.G) + (a.B - b.B) * (a.B - b.B));

            var samples = new[]
            {
                SamplePatch(7, 7),
                SamplePatch(S - 8, 7),
                SamplePatch(S / 2, 6),
                SamplePatch(6, S / 3),
                SamplePatch(S - 7, S / 3),
                SamplePatch(7, S - 8),
                SamplePatch(S - 8, S - 8),
            };
            var mid = SamplePatch(S / 2, S / 2);

            // Detect dominant uniform background along perimeter (handles thin edge borders / landscape & portrait shots)
            int bestSupport = 0;
            (double R, double G, double B, double Spread) bestBg = default;
            for (int i = 0; i < samples.Length; i++)
            {
                if (samples[i].Spread > 26) continue;
                int support = 0;
                for (int j = 0; j < samples.Length; j++)
                    if (samples[j].Spread <= 32 && Dist(samples[i], samples[j]) < 40)
                        support++;
                if (support > bestSupport)
                {
                    bestSupport = support;
                    bestBg = samples[i];
                }
            }

            if (bestSupport >= 2 && Dist(bestBg, mid) > 30)
                return (true, "cutout");

            return (false, "circle");
        }
        catch
        {
            return (false, "circle");
        }
    }

    private static void RemoveBorderBackground(byte[] px, int w, int h, int x0, int y0, int x1, int y1, int tolerance)
    {
        // Sample inset perimeter ring of the actual drawn image (skips outer letterbox padding & thin scanner borders)
        int bw = Math.Max(4, x1 - x0);
        int bh = Math.Max(4, y1 - y0);
        int ix0 = Math.Min(x1, x0 + Math.Min(5, bw / 10));
        int ix1 = Math.Max(x0, x1 - Math.Min(5, bw / 10));
        int iy0 = Math.Min(y1, y0 + Math.Min(5, bh / 10));
        int iy1 = Math.Max(y0, y1 - Math.Min(5, bh / 10));

        var candidates = new List<(byte R, byte G, byte B)>();
        void AddSample(int x, int y)
        {
            x = Math.Clamp(x, x0, x1);
            y = Math.Clamp(y, y0, y1);
            int p = (y * w + x) * 4;
            if (px[p + 3] > 20) candidates.Add((px[p + 2], px[p + 1], px[p]));
        }

        for (int i = 0; i <= 5; i++)
        {
            double t = i / 5.0;
            int tx = (int)Math.Round(ix0 + (ix1 - ix0) * t);
            AddSample(tx, iy0);
        }
        for (int i = 1; i <= 4; i++)
        {
            double t = i / 5.0;
            int ty = (int)Math.Round(iy0 + (iy1 - iy0) * t);
            AddSample(ix0, ty);
            AddSample(ix1, ty);
        }
        AddSample(ix0, iy1);
        AddSample(ix1, iy1);
        if (candidates.Count == 0) return;

        // Pick the dominant background color cluster on the perimeter so thin frame artifacts can't hijack refs
        static double RgbDist((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
        {
            double dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
            return Math.Sqrt(dr * dr + dg * dg + db * db);
        }

        int bestIdx = 0, bestCount = -1;
        for (int i = 0; i < candidates.Count; i++)
        {
            int cnt = 0;
            for (int j = 0; j < candidates.Count; j++)
                if (RgbDist(candidates[i], candidates[j]) <= 36) cnt++;
            if (cnt > bestCount) { bestCount = cnt; bestIdx = i; }
        }

        var refs = new List<(byte R, byte G, byte B)>();
        var anchor = candidates[bestIdx];
        foreach (var c in candidates)
        {
            if (RgbDist(c, anchor) <= 38)
            {
                bool dup = false;
                foreach (var r in refs) if (RgbDist(c, r) < 8) { dup = true; break; }
                if (!dup) refs.Add(c);
                if (refs.Count >= 6) break;
            }
        }
        if (refs.Count == 0) refs.Add(anchor);

        double maxDist = 13.0 + tolerance * 1.55;
        double stepLimit = maxDist * 0.84;
        double featherBand = 22.0;
        var visited = new bool[w * h];
        var isBg = new bool[w * h];
        var q = new Queue<int>(w * 4);

        double ColorDist(int idx)
        {
            int p = idx * 4;
            if (px[p + 3] <= 12) return 0;
            byte r = px[p + 2], g = px[p + 1], b = px[p];
            double best = double.MaxValue;
            for (int k = 0; k < refs.Count; k++)
            {
                double dr = r - refs[k].R;
                double dg = g - refs[k].G;
                double db = b - refs[k].B;
                double d = Math.Sqrt(dr * dr + dg * dg + db * db);
                if (d < best) best = d;
            }
            return best;
        }

        double PixelDiff(int i1, int i2)
        {
            int p1 = i1 * 4, p2 = i2 * 4;
            double dr = px[p1 + 2] - px[p2 + 2];
            double dg = px[p1 + 1] - px[p2 + 1];
            double db = px[p1] - px[p2];
            return Math.Sqrt(dr * dr + dg * dg + db * db);
        }

        void TrySeed(int x, int y, double seedMult)
        {
            if (x < 0 || y < 0 || x >= w || y >= h) return;
            int idx = y * w + x;
            if (visited[idx]) return;
            if (px[idx * 4 + 3] <= 12 || ColorDist(idx) <= maxDist * seedMult)
            {
                visited[idx] = true;
                isBg[idx] = true;
                q.Enqueue(idx);
            }
        }

        // Seed along the image edge & an inset ring so 1-4px scanner/frame edges don't seal off the background
        for (int x = x0; x <= x1; x++)
        {
            TrySeed(x, y0, 1.0);
            TrySeed(x, y1, 0.92);
            if (x >= ix0 && x <= ix1) TrySeed(x, iy0, 0.85);
        }
        for (int y = y0; y <= y1; y++)
        {
            TrySeed(x0, y, 1.0);
            TrySeed(x1, y, 1.0);
            if (y >= iy0 && y <= iy1)
            {
                TrySeed(ix0, y, 0.85);
                TrySeed(ix1, y, 0.85);
            }
        }

        while (q.Count > 0)
        {
            int cur = q.Dequeue();
            int cx = cur % w, cy = cur / w;
            void TryNeighbor(int nx, int ny)
            {
                if (nx < x0 || ny < y0 || nx > x1 || ny > y1) return;
                int ni = ny * w + nx;
                if (visited[ni]) return;
                visited[ni] = true;
                if (ColorDist(ni) <= maxDist && PixelDiff(cur, ni) <= stepLimit)
                {
                    isBg[ni] = true;
                    q.Enqueue(ni);
                }
            }
            TryNeighbor(cx - 1, cy);
            TryNeighbor(cx + 1, cy);
            TryNeighbor(cx, cy - 1);
            TryNeighbor(cx, cy + 1);
        }

        // Clear 1-3px outer frame lines (scanner borders / screenshot edges) where background lies right behind them
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                int idx = y * w + x;
                if (isBg[idx]) continue;
                bool nearL = x <= x0 + 2, nearR = x >= x1 - 2, nearT = y <= y0 + 2, nearB = y >= y1 - 2;
                if (!nearL && !nearR && !nearT && !nearB) continue;
                int probeX = nearL ? Math.Min(x1, x0 + 4) : nearR ? Math.Max(x0, x1 - 4) : x;
                int probeY = nearT ? Math.Min(y1, y0 + 4) : nearB ? Math.Max(y0, y1 - 4) : y;
                if (isBg[probeY * w + probeX])
                    isBg[idx] = true;
            }
        }

        // Remove enclosed background pockets (e.g. between legs/arms) strictly matching outer background
        double pocketMaxDist = Math.Min(26.0, maxDist * 0.44);
        var pocketSeen = new bool[w * h];
        var pocketList = new List<int>(128);
        var pq = new Queue<int>(128);
        for (int y = y0 + 2; y < y1 - 3; y++)
        {
            for (int x = x0 + 2; x < x1 - 1; x++)
            {
                int start = y * w + x;
                if (isBg[start] || pocketSeen[start] || px[start * 4 + 3] <= 20) continue;
                if (ColorDist(start) > pocketMaxDist) continue;

                pocketSeen[start] = true;
                pocketList.Clear();
                pq.Enqueue(start);
                int maxPy = y, coreCount = 0;
                while (pq.Count > 0)
                {
                    int cur = pq.Dequeue();
                    pocketList.Add(cur);
                    if (ColorDist(cur) <= 18.0) coreCount++;
                    int cx = cur % w, cy = cur / w;
                    if (cy > maxPy) maxPy = cy;
                    void TryP(int nx, int ny)
                    {
                        if (nx < x0 || ny < y0 || nx > x1 || ny > y1) return;
                        int ni = ny * w + nx;
                        if (isBg[ni] || pocketSeen[ni] || px[ni * 4 + 3] <= 20) return;
                        if (ColorDist(ni) > pocketMaxDist) return;
                        pocketSeen[ni] = true;
                        pq.Enqueue(ni);
                    }
                    TryP(cx - 1, cy); TryP(cx + 1, cy); TryP(cx, cy - 1); TryP(cx, cy + 1);
                }

                if (pocketList.Count >= 22 && maxPy < y1 - 3 && coreCount >= pocketList.Count * 0.65)
                {
                    foreach (int pIdx in pocketList) isBg[pIdx] = true;
                }
            }
        }

        // Clear flood-filled background + feather immediate boundary pixels
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                int idx = y * w + x;
                if (isBg[idx])
                {
                    px[idx * 4 + 3] = 0;
                    continue;
                }
                bool touchesBg = (x > 0 && isBg[idx - 1]) || (x < w - 1 && isBg[idx + 1])
                              || (y > 0 && isBg[idx - w]) || (y < h - 1 && isBg[idx + w]);
                if (touchesBg)
                {
                    double d = ColorDist(idx);
                    if (d <= maxDist * 1.12)
                    {
                        px[idx * 4 + 3] = (byte)Math.Round(px[idx * 4 + 3] * 0.28);
                    }
                    else
                    {
                        double alphaScale = Math.Clamp((d - maxDist * 0.72) / featherBand, 0.25, 1.0);
                        px[idx * 4 + 3] = (byte)Math.Round(px[idx * 4 + 3] * alphaScale);
                    }
                }
            }
        }
    }

    private static void RemoveEdgeFrameSpecks(byte[] px, int w, int h, int x0, int y0, int x1, int y1)
    {
        // Drop tiny isolated border-edge artifacts (e.g., 1-8px red/black ID card border strips) while preserving real subject parts
        var seen = new bool[w * h];
        var comp = new List<int>(256);
        var q = new Queue<int>(256);
        var components = new List<(List<int> Pixels, bool RimOnly)>();

        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                int start = y * w + x;
                if (seen[start] || px[start * 4 + 3] <= 20) continue;
                seen[start] = true;
                comp.Clear();
                q.Enqueue(start);
                bool hasInterior = false;
                while (q.Count > 0)
                {
                    int cur = q.Dequeue();
                    comp.Add(cur);
                    int cx = cur % w, cy = cur / w;
                    if (cx >= x0 + 8 && cx <= x1 - 8 && cy >= y0 + 9 && cy <= y1 - 4)
                        hasInterior = true;
                    void Push(int nx, int ny)
                    {
                        if (nx < x0 || ny < y0 || nx > x1 || ny > y1) return;
                        int ni = ny * w + nx;
                        if (seen[ni] || px[ni * 4 + 3] <= 20) return;
                        seen[ni] = true;
                        q.Enqueue(ni);
                    }
                    Push(cx - 1, cy); Push(cx + 1, cy); Push(cx, cy - 1); Push(cx, cy + 1);
                }
                components.Add((new List<int>(comp), !hasInterior));
            }
        }
        if (components.Count <= 1) return;
        int maxCount = 0;
        foreach (var c in components) if (c.Pixels.Count > maxCount) maxCount = c.Pixels.Count;
        int minKeep = Math.Max(60, (int)(maxCount * 0.05));
        foreach (var c in components)
        {
            if (c.RimOnly && c.Pixels.Count < minKeep)
                foreach (int idx in c.Pixels) px[idx * 4 + 3] = 0;
        }
    }

    private static BitmapSource AutoFitNonTransparent(WriteableBitmap wb, byte[] px, int size, int paddingPx)
    {
        int minX = size, minY = size, maxX = -1, maxY = -1;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (px[(y * size + x) * 4 + 3] > 20)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }
        if (maxX <= minX || maxY <= minY) return wb;

        int cw = maxX - minX + 1, ch = maxY - minY + 1;
        if (cw >= size - 24 && ch >= size - 24) return wb;

        double target = size - paddingPx * 2.0;
        double scale = Math.Min(target / cw, target / ch);
        double dw = cw * scale, dh = ch * scale;
        double dx = (size - dw) * 0.5, dy = (size - dh) * 0.5;

        var cropped = new CroppedBitmap(wb, new Int32Rect(minX, minY, cw, ch));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
            dc.DrawImage(cropped, new Rect(dx, dy, dw, dh));

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        return rtb;
    }

    public static (string? ModelJson, string? PngBase64) ExportCompactSnapshot(string kind)
    {
        if (!IsCustomKind(kind)) return (null, null);
        var model = Find(kind);
        if (model == null) return (null, null);
        var bmp = GetBitmap(model.ImageFile);
        if (bmp == null) return (null, null);
        try
        {
            double scale = Math.Min(1.0, 64.0 / Math.Max(1, Math.Max(bmp.PixelWidth, bmp.PixelHeight)));
            BitmapSource scaled = scale < 0.99 ? new TransformedBitmap(bmp, new ScaleTransform(scale, scale)) : bmp;
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(scaled));
            using var ms = new MemoryStream();
            enc.Save(ms);
            string json = System.Text.Json.JsonSerializer.Serialize(model);
            return (json, Convert.ToBase64String(ms.ToArray()));
        }
        catch { return (null, null); }
    }

    public static (CustomPetModel? Model, BitmapSource? Bitmap) ImportCompactSnapshot(string? modelJson, string? pngBase64)
    {
        if (string.IsNullOrWhiteSpace(modelJson) || string.IsNullOrWhiteSpace(pngBase64)) return (null, null);
        try
        {
            var model = System.Text.Json.JsonSerializer.Deserialize<CustomPetModel>(modelJson);
            if (model == null) return (null, null);
            byte[] bytes = Convert.FromBase64String(pngBase64);
            using var ms = new MemoryStream(bytes);
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            return (model, bi);
        }
        catch { return (null, null); }
    }
}
