using System.Windows;

namespace LineLens;

internal static class PlayerPicture
{
    // Work on the original BGRA buffer, never the OCR band or the mask's normalized coordinates.
    internal static Int32Rect Find(byte[] pixels, int stride, Int32Rect client, Rect? anchor)
    {
        int left = client.X, top = client.Y, right = left + client.Width, bottom = top + client.Height;
        if (client.Width < 16 || client.Height < 16) return default;
        if (anchor is { } caption && !new Rect(left, top, client.Width, client.Height).Contains(caption)) return default;

        // Remove a docked playlist before looking for horizontal edges: the bars often stop at the split.
        bool uncertainSplit = false;
        int x1 = Inset(left, 1, client.Width, top, bottom, vertical: true);
        int x2 = Inset(right - 1, -1, client.Width, top, bottom, vertical: true);
        left += x1;
        right -= x2;
        if (right - left < client.Width * .25 || (uncertainSplit && x1 + x2 == 0 && anchor == null)) return default;
        int y1 = Inset(top, 1, client.Height, left, right, vertical: false);
        int y2 = Inset(bottom - 1, -1, client.Height, left, right, vertical: false);
        top += y1;
        bottom -= y2;
        if (bottom - top < client.Height * .25) return default;

        // A pillarbox inside the player can be obscured by its title and transport bars.
        if (y1 + y2 > 0)
        {
            int width = right - left;
            left += Inset(left, 1, width, top, bottom, vertical: true, blackOnly: true);
            right -= Inset(right - 1, -1, width, top, bottom, vertical: true, blackOnly: true);
        }
        if (anchor is { } box)
        {
            if (box.Left < left || box.Right > right || box.Top < top || box.Bottom > bottom) return default;
            // A strongly displaced subtitle without a matching split is not a safe whole-window fallback.
            if (Math.Abs(box.Left + box.Width / 2 - (left + right) / 2d) > (right - left) * .14) return default;
        }
        return new(left, top, right - left, bottom - top);

        int Inset(int edge, int direction, int length, int start, int end, bool vertical, bool blackOnly = false)
        {
            // Scan from the interior outwards so nested bars beat the outer window chrome.
            // A boundary needs a long aligned color jump AND a flat strip on the outside.
            const int samples = 48;
            int step = direction * (vertical ? 4 : stride * 4);
            int cross = vertical ? stride * 4 : 4;
            int origin = edge * (vertical ? 4 : stride * 4);
            Span<int> offsets = stackalloc int[samples];
            for (int i = 0; i < samples; i++)
                offsets[i] = (start + (end - start) * (2 * i + 1) / (2 * samples)) * cross;
            int limit = length * (vertical ? 44 : 36) / 100;
            for (int n = limit; n >= 2; n--)
            {
                int outside = origin + (n - 1) * step;
                int changes = 0;
                for (int i = 0; i < samples; i += 4)
                {
                    int p = outside + offsets[i];
                    if (Different(p, p + step, 3)) changes++;
                }
                if (changes < 6) continue;

                int flat = 0, jumps = 0, color = outside, balance = 0;
                foreach (int offset in offsets)
                {
                    if (balance == 0) color = outside + offset;
                    balance += Different(color, outside + offset, 2) ? -1 : 1;
                }
                bool black = pixels[color] <= 8 && pixels[color + 1] <= 8 && pixels[color + 2] <= 8;
                if (blackOnly && !black) continue;
                int depth = Math.Min(n - 1, Math.Max(2, length / 100));
                foreach (int offset in offsets)
                {
                    int p = outside + offset;
                    if (Different(p, p + step, black ? 3 : 6) && Different(p, p + (depth + 1) * step, 3)) jumps++;
                    if (!Different(p, color, 2) && (!Different(p, p - depth * step, 2) ||
                        !Different(p, p - (depth / 2) * step, 2))) flat++;
                }
                if (jumps >= 29 && flat >= 30) return n;
                if (vertical && jumps >= 40 && n > length / 10) uncertainSplit = true;
            }
            return 0;
        }

        bool Different(int a, int b, int tolerance) =>
            Math.Abs(pixels[a] - pixels[b]) > tolerance || Math.Abs(pixels[a + 1] - pixels[b + 1]) > tolerance ||
            Math.Abs(pixels[a + 2] - pixels[b + 2]) > tolerance;
    }
}
