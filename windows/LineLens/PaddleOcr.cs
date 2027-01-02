using System.Buffers;
using System.IO;
using System.Numerics.Tensors;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Microsoft.ML.OnnxRuntime;
using Windows.Graphics.Imaging;

namespace LineLens;

internal sealed class PaddleOcr : IDisposable
{
    private readonly InferenceSession detector;
    private readonly InferenceSession recognizer;
    private readonly string[] alphabet;

    static PaddleOcr()
    {
        // Windows can supply a different, ABI-incompatible onnxruntime.dll
        // if the ZIP was partially extracted. Never probe PATH or fall back to it.
        OrtEnv.DisableDllImportResolver = true;
        NativeLibrary.SetDllImportResolver(typeof(OrtEnv).Assembly, (name, _, _) =>
        {
            if (name != "onnxruntime") return IntPtr.Zero;
            string path = Path.Combine(AppContext.BaseDirectory, "onnxruntime.dll");
            using var file = File.OpenRead(path);
            Verify("onnxruntime.dll", SHA256.HashData(file));
            return NativeLibrary.Load(path);
        });
    }

    internal PaddleOcr(string model = "small")
    {
        OrtEnv.Instance().DisableTelemetryEvents();
        using var options = new SessionOptions
        {
            IntraOpNumThreads = 3, InterOpNumThreads = 1, LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR
        };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        alphabet = Alphabet(Encoding.UTF8.GetString(Asset(model + ".yml")).TrimEnd('\n').Split('\n'));
        detector = new InferenceSession(Asset("det.onnx"), options);
        try { recognizer = new InferenceSession(Asset(model + ".onnx"), options); }
        catch { detector.Dispose(); throw; }
    }

    private static byte[] Asset(string name)
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "ocr", name));
        Verify(name, SHA256.HashData(bytes));
        return bytes;
    }

    private static void Verify(string name, byte[] digest)
    {
        var hash = typeof(PaddleOcr).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(item => item.Key == "OCR." + name)?.Value;
        if (!Convert.ToHexString(digest).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"OCR asset mismatch: {name}");
    }

    public void Dispose()
    {
        recognizer.Dispose();
        detector.Dispose();
    }

    private static string[] Alphabet(string[] lines)
    {
        int start = Array.IndexOf(lines, "  character_dict:");
        if (start < 0 || !lines.Contains("  name: CTCLabelDecode")) throw new InvalidDataException("Invalid OCR dictionary.");
        var tokens = new List<string> { "" };
        foreach (var line in lines.Skip(start + 1))
        {
            if (!line.StartsWith("  - ", StringComparison.Ordinal)) throw new InvalidDataException("Invalid dictionary entry.");
            var token = line[4..];
            if (token is ['\'', .., '\'']) token = token[1..^1].Replace("''", "'");
            if (token.EnumerateRunes().Count() != 1) throw new InvalidDataException("Invalid OCR token.");
            tokens.Add(token);
        }
        tokens.Add(" ");
        return tokens.ToArray();
    }

    public string Read(SoftwareBitmap image, string title, bool web, CancellationToken cancellation,
        List<Row>? frameRows = null, Rect? hint = null, bool anchorOnly = false)
    {
        cancellation.ThrowIfCancellationRequested();
        int width = image.PixelWidth, height = (int)Math.Ceiling(image.PixelHeight * (web ? 0.80 : 0.39));
        int top = image.PixelHeight - height;
        if (hint is { } box)
        {
            double center = box.Y + box.Height / 2, radius = Math.Min(.22, box.Height * 1.95);
            top = Math.Max(top, (int)((center - radius) * image.PixelHeight));
            height = Math.Min(image.PixelHeight, (int)Math.Ceiling((center + radius) * image.PixelHeight)) - top;
            if (height < 32) return "";
        }
        using var gray = SoftwareBitmap.Convert(image, BitmapPixelFormat.Gray8, BitmapAlphaMode.Ignore);
        int length = checked(width * image.PixelHeight);
        int w = Math.Clamp((int)Math.Round(width / 32.0), 1, hint != null ? 20 : 32) * 32;
        int h = Math.Clamp((int)Math.Round(height * (double)w / width / 32), 1, 32) * 32;
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        // Reuse the detection tensor for the first recognition worker.
        using var tensor = MemoryPool<float>.Shared.Rent(3 * Math.Max(w * h, 3200 * 48));
        try
        {
            gray.CopyToBuffer(buffer.AsBuffer(0, length));
            var pixels = buffer.AsMemory(top * width, width * height);
            var boxes = Detect(pixels.Span, width, height, w, h, tensor.Memory[..(3 * w * h)]);
            return ReadLines(pixels, width, height, title, web, boxes, tensor.Memory, cancellation,
                frameRows, top, image.PixelHeight, anchorOnly);
        }
        finally
        {
            tensor.Memory.Span.Clear();
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private string ReadLines(ReadOnlyMemory<byte> pixels, int width, int height, string title, bool web,
        List<Rect> boxes, Memory<float> tensor, CancellationToken cancellation, List<Row>? frameRows, int bandTop, int frameHeight,
        bool anchorOnly)
    {
        var candidates = boxes.Where(box => box.Height >= height * (web ? 0.016 : 0.033) &&
                     box.Left + box.Width / 2 < width * (web ? 0.70 : 0.68) &&
                     (web || box.Left + box.Width / 2 > width * 0.25))
                 .OrderByDescending(box => box.Height).Take(10).ToArray();
        var results = new Row[candidates.Length];
        void ReadLine(int index, Memory<float> input)
        {
            cancellation.ThrowIfCancellationRequested();
            var box = candidates[index];
            // The final punctuation often falls just beyond the detection map.
            var crop = Rect.Inflate(box, Math.Ceiling(box.Height * 0.23), 0);
            crop.Intersect(new Rect(0, 0, width, height));
            var (text, score) = Recognize(pixels.Span, width, crop, input);
            if (score >= 0.70) results[index] = new Row(text, box, Outlined: !web);
        }
        // Run the two paired recognitions concurrently on larger CPUs. Keep the
        // detector and caption-only path serial and preserve detection order.
        if (frameRows != null && !anchorOnly && candidates.Length >= 2 && Environment.ProcessorCount >= 8)
        {
            using var second = MemoryPool<float>.Shared.Rent(3 * 3200 * 48);
            try
            {
                Parallel.Invoke(new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = 2 },
                    () => { for (int i = 0; i < candidates.Length; i += 2) ReadLine(i, tensor); },
                    () => { for (int i = 1; i < candidates.Length; i += 2) ReadLine(i, second.Memory); });
            }
            catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OnnxRuntimeException or InvalidDataException))
            {
                throw new InvalidDataException("OCR inference failed.", ex);
            }
            finally { second.Memory.Span.Clear(); }
        }
        else for (int i = 0; i < candidates.Length; i++) ReadLine(i, tensor);
        var rows = results.Where(row => row.Text != null).ToList();
        cancellation.ThrowIfCancellationRequested();
        Subtitles.RemoveCredits(rows, rows, width, frameHeight, bandTop);
        frameRows?.AddRange(rows.Select(row => row.InFrame(bandTop)));
        return Subtitles.Select(rows, width, height, title, web, landmarks: rows);
    }

    private static void Resize(ReadOnlySpan<byte> pixels, int stride, Rect box, int width, int height, Span<float> data, bool detect)
    {
        int size = data.Length / 3;
        int pitch = size / height;
        if (pitch > width) data.Clear();
        double dx = box.Width / width, dy = box.Height / height;
        for (int y = 0; y < height; y++)
        {
            double sy = Math.Clamp((y + 0.5) * dy - 0.5, 0, box.Height - 1);
            int top = ((int)box.Top + (int)sy) * stride + (int)box.Left;
            int bottom = sy < box.Height - 1 ? top + stride : top;
            double fy = sy - (int)sy;
            for (int x = 0; x < width; x++)
            {
                double sx = Math.Clamp((x + 0.5) * dx - 0.5, 0, box.Width - 1);
                int a = (int)sx, b = sx < box.Width - 1 ? a + 1 : a;
                double fx = sx - a;
                double upper = pixels[top + a] * (1 - fx) + pixels[top + b] * fx;
                double lower = pixels[bottom + a] * (1 - fx) + pixels[bottom + b] * fx;
                float v = (float)Math.Round(upper * (1 - fy) + lower * fy) / 255;
                int i = y * pitch + x;
                if (detect)
                {
                    data[i] = (v - 0.485f) / 0.229f;
                    data[i + size] = (v - 0.456f) / 0.224f;
                    data[i + 2 * size] = (v - 0.406f) / 0.225f;
                }
                else data[i] = data[i + size] = data[i + 2 * size] = 2 * v - 1;
            }
        }
    }

    private List<Rect> Detect(ReadOnlySpan<byte> pixels, int width, int height, int w, int h, Memory<float> data)
    {
        Resize(pixels, width, new Rect(0, 0, width, height), w, h, data.Span, true);
        using var input = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance, data, [1, 3, h, w]);
        using var options = new RunOptions();
        using var outputs = detector.Run(options, detector.InputNames, [input], detector.OutputNames);
        // DB text cores are horizontal subtitle fragments, not rotated document polygons.
        var map = outputs.Single().GetTensorMutableDataAsSpan<float>();
        if (map.Length != w * h) throw new InvalidDataException("Unexpected text map.");
        var boxes = new List<Rect>();
        using var memory = MemoryPool<int>.Shared.Rent(map.Length);
        var queue = memory.Memory.Span;
        for (int i = 0; i < map.Length && boxes.Count < 3000; i++)
        {
            if (map[i] < 0.2f) continue;
            int left = w, right = 0, top = h, bottom = 0, tail = 1;
            float sum = map[i];
            map[i] = 0;
            queue[0] = i;
            for (int j = 0; j < tail; j++)
            {
                int p = queue[j], x = p % w, y = p / w;
                left = Math.Min(left, x);
                right = Math.Max(right, x + 1);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y + 1);
                for (int yy = Math.Max(y - 1, 0); yy <= Math.Min(y + 1, h - 1); yy++)
                for (int xx = Math.Max(x - 1, 0); xx <= Math.Min(x + 1, w - 1); xx++)
                {
                    int index = yy * w + xx;
                    if (map[index] < 0.2f) continue;
                    sum += map[index];
                    map[index] = 0;
                    queue[tail++] = index;
                }
            }
            int dx = right - left, dy = bottom - top;
            if (dy < 3 || dx < dy || sum < 0.4 * tail) continue;
            double pad = 0.7 * dx * dy / (dx + dy);
            int x0 = Math.Max(0, (int)((left - pad) * width / w));
            int y0 = Math.Max(0, (int)((top - pad) * height / h));
            int x1 = Math.Min(width, (int)Math.Ceiling((right + pad) * width / w));
            int y1 = Math.Min(height, (int)Math.Ceiling((bottom + pad) * height / h));
            boxes.Add(new Rect(x0, y0, x1 - x0, y1 - y0));
        }
        // DB expands each word independently. Merge touching neighbours before CTC
        // so a short word between two overlapping boxes cannot move to the end.
        var lines = new List<Rect>();
        foreach (var box in boxes.OrderBy(box => box.Left))
        {
            int index = lines.FindLastIndex(left =>
                Math.Abs(left.Top + left.Height / 2 - box.Top - box.Height / 2) < Math.Max(left.Height, box.Height) * 0.32 &&
                Math.Min(left.Height, box.Height) >= Math.Max(left.Height, box.Height) * 0.48 &&
                box.Left - left.Right < Math.Min(left.Height, box.Height) * 0.5);
            if (index < 0) lines.Add(box);
            else lines[index] = Rect.Union(lines[index], box);
        }
        return lines;
    }

    private (string Text, float Score) Recognize(ReadOnlySpan<byte> pixels, int stride, Rect box, Memory<float> tensor)
    {
        int w = Math.Clamp((int)(box.Width * 48 / box.Height), 1, 3200);
        int pitch = Math.Max(w, 320);
        tensor = tensor[..(3 * pitch * 48)];
        var data = tensor.Span;
        Resize(pixels, stride, box, w, 48, data, false);
        int dark = 0, mid = 0, bright = 0;
        for (int y = 0; y < 48; y++)
        for (int i = y * pitch; i < y * pitch + w; i++)
        {
            if (data[i] < -0.75f) dark++;
            if (data[i] is > -0.2f and < 0.5f) mid++;
            if (data[i] > 0.53f) bright++;
        }
        if (bright < w * 48 * 0.015) return ("", 0);
        // Suppress localized glare only on dark backings. On pale scenes the
        // anti-aliased outline itself is evidence; don't threshold it away.
        if (dark > w * 48 * 0.28 && mid > w * 48 * 0.05)
        {
            for (int y = 0; y < 3 * 48; y++)
            for (int i = y * pitch; i < y * pitch + w; i++)
                data[i] = Math.Clamp((data[i] - 0.48f) * 3, -1, 1);
        }
        using var input = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance, tensor, [1, 3, 48, pitch]);
        using var options = new RunOptions();
        using var outputs = recognizer.Run(options, recognizer.InputNames, [input], recognizer.OutputNames);
        var result = outputs.Single();
        if (result.GetTensorTypeAndShape().Shape[^1] != alphabet.Length) throw new InvalidDataException("Unexpected OCR alphabet.");
        var logits = result.GetTensorDataAsSpan<float>();
        int last = 0, count = 0;
        float sum = 0;
        var text = new StringBuilder();
        for (int i = 0; i < logits.Length; i += alphabet.Length)
        {
            var scores = logits.Slice(i, alphabet.Length);
            int index = TensorPrimitives.IndexOfMax(scores);
            if (index != 0 && index != last)
            {
                text.Append(alphabet[index]);
                sum += scores[index];
                count++;
            }
            last = index;
        }
        return (text.ToString().Trim(), sum / Math.Max(1, count));
    }
}
