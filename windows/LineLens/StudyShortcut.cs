using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Interop;

namespace LineLens;

internal sealed class StudyShortcut : IDisposable
{
    private readonly int id;
    private readonly HwndSource source;
    private readonly Action pressed;

    public StudyShortcut(HwndSource source, VideoChord chord, Action pressed, int? registrationId = null)
    {
        this.source = source;
        this.pressed = pressed;
        id = registrationId ?? (int)chord.Modifiers * 256 + chord.Key;
        if (!RegisterHotKey(source.Handle, id, 0x4000 | chord.Modifiers, chord.Key))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        source.AddHook(HandleMessage);
    }

    private nint HandleMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int wmHotkey = 0x0312;
        if (message == wmHotkey && wParam == id)
        {
            handled = true;
            pressed();
        }
        return 0;
    }

    public void Dispose()
    {
        if (source.IsDisposed) return;
        if (!UnregisterHotKey(source.Handle, id)) throw new Win32Exception(Marshal.GetLastWin32Error());
        source.RemoveHook(HandleMessage);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}

internal sealed record VideoChord(uint Modifiers, char Key)
{
    public static readonly Dictionary<uint, string> Options = new()
    {
        [1] = "Alt",
        [2] = "Ctrl",
        [3] = "Ctrl+Alt",
        [6] = "Ctrl+Shift",
        [5] = "Alt+Shift",
        [7] = "Shift+Ctrl+Alt"
    };
    public static readonly VideoChord Study = new(1, '1');
    public static readonly VideoChord Follow = new(1, '2');
    public static readonly VideoChord Mask = new(1, '3');
    public static readonly VideoChord AlternateMask = new(2, '3');
    public static readonly VideoChord AlternateStudy = new(2, '1');
    public static readonly VideoChord AlternateFollow = new(2, '2');
    public bool Valid => Options.ContainsKey(Modifiers) && (char.IsAsciiLetterUpper(Key) || char.IsAsciiDigit(Key));
    public override string ToString() => $"{Options[Modifiers]}+{Key}";
}

internal enum VideoAction { Study, Follow, Mask }

internal sealed class VideoBindings(string? folder, Func<VideoChord, Action, IDisposable> register,
    Action study, Action follow, Action mask) : IDisposable
{
    private sealed record Preferences(VideoChord Study, VideoChord Follow, VideoChord? Mask);
    private readonly string? file = folder == null ? null : Path.Combine(folder, "shortcuts.json");
    private readonly IDisposable?[] registrations = new IDisposable?[3];
    public VideoChord Study { get; private set; } = VideoChord.Study;
    public VideoChord Follow { get; private set; } = VideoChord.Follow;
    public VideoChord Mask { get; private set; } = VideoChord.Mask;
    public int MaskError { get; private set; }
    public int StudyError { get; private set; }
    public int FollowError { get; private set; }

    public void Start()
    {
        if (registrations.Any(r => r != null)) return;
        if (file != null && File.Exists(file))
        {
            try
            {
                var value = JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(file));
                if (value is not { Study.Valid: true, Follow.Valid: true } || value.Study == value.Follow) throw new JsonException();
                Study = value.Study;
                Follow = value.Follow;
                if (value.Mask is { Valid: true }) Mask = value.Mask;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                StudyError = FollowError = MaskError = 13;
                throw new StudyException("无法读取视频快捷键，请在设置中重新指定。");
            }
        }
        if (Study != VideoChord.Study || Follow != VideoChord.Follow)
        {
            try { registrations[0] = register(Study, study); }
            catch (Win32Exception ex) { StudyError = ex.NativeErrorCode; }
            try { registrations[1] = register(Follow, follow); }
            catch (Win32Exception ex) { FollowError = ex.NativeErrorCode; }
        }
        else
        {
            int error = TryPair(VideoChord.Study, VideoChord.Follow);
            if (error == 1409) error = TryPair(VideoChord.AlternateStudy, VideoChord.AlternateFollow);
            StudyError = FollowError = error;
        }
        // A legacy pair may already own Alt+3. Never displace either saved action.
        foreach (var candidate in new[] { Mask, VideoChord.AlternateMask }.Distinct())
        {
            if (candidate == Study || candidate == Follow) { MaskError = 1409; continue; }
            try
            {
                registrations[2] = register(candidate, mask);
                Mask = candidate;
                MaskError = 0;
                break;
            }
            catch (Win32Exception ex)
            {
                MaskError = ex.NativeErrorCode;
                if (MaskError != 1409 || Mask != VideoChord.Mask) break;
            }
        }
    }

    private int TryPair(VideoChord first, VideoChord second)
    {
        IDisposable? candidate = null;
        try
        {
            candidate = register(first, study);
            registrations[1] = register(second, follow);
            registrations[0] = candidate;
            Study = first;
            Follow = second;
            return 0;
        }
        catch (Win32Exception ex)
        {
            // Release the first key before trying a different pair. Never mix defaults.
            try { candidate?.Dispose(); }
            catch (Win32Exception cleanup)
            {
                registrations[0] = candidate;
                Study = first;
                Follow = second;
                FollowError = ex.NativeErrorCode;
                throw new StudyException($"无法释放 {first}（{cleanup.NativeErrorCode}），请在设置中更改快捷键。");
            }
            return ex.NativeErrorCode;
        }
    }

    private void Save(Preferences value)
    {
        if (file == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(value));
            File.Move(temp, file, true);
        }
        finally { File.Delete(temp); }
    }

    public VideoChord Chord(VideoAction action) => action switch
    {
        VideoAction.Study => Study, VideoAction.Follow => Follow, _ => Mask
    };

    public void Change(VideoAction action, VideoChord chord)
    {
        if (!chord.Valid) throw new StudyException("请选择修饰键和一个字母或数字。");
        if (Enum.GetValues<VideoAction>().Any(other => other != action && Chord(other) == chord))
            throw new StudyException("精读、跟看和遮中文需要不同的快捷键。");
        int index = (int)action;
        var prior = new Preferences(Study, Follow, Mask);
        var next = action switch
        {
            VideoAction.Study => prior with { Study = chord },
            VideoAction.Follow => prior with { Follow = chord },
            _ => prior with { Mask = chord }
        };
        IDisposable? replacement = null;
        try
        {
            if (prior == next && registrations[index] != null)
            {
                Save(next);
                return;
            }
            replacement = register(chord, action switch { VideoAction.Study => study, VideoAction.Follow => follow, _ => mask });
            Save(next);
            try { registrations[index]?.Dispose(); }
            catch (Win32Exception)
            {
                Save(prior);
                throw;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            try { replacement?.Dispose(); }
            catch (Win32Exception cleanup) { throw new StudyException($"无法释放 {chord}（{cleanup.NativeErrorCode}），请重启应用。"); }
            throw new StudyException(ex is Win32Exception win32
                ? $"无法应用 {chord}（{win32.NativeErrorCode}），原快捷键未更改。"
                : "无法保存快捷键，原快捷键未更改。");
        }
        registrations[index] = replacement;
        if (action == VideoAction.Study) { Study = chord; StudyError = 0; }
        else if (action == VideoAction.Follow) { Follow = chord; FollowError = 0; }
        else { Mask = chord; MaskError = 0; }
    }

    public void Dispose()
    {
        for (int i = 0; i < registrations.Length; i++)
        {
            try { registrations[i]?.Dispose(); }
            catch (Win32Exception ex) { System.Diagnostics.Trace.TraceWarning("Hotkey release failed: {0}", ex.NativeErrorCode); }
            registrations[i] = null;
        }
    }
}
