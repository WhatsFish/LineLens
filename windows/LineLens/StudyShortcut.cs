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

    public StudyShortcut(HwndSource source, char key, Action pressed, bool alternate = false)
        : this(source, new VideoChord(alternate ? 7u : 3u, key), pressed, key) { }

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
        source.RemoveHook(HandleMessage);
        UnregisterHotKey(source.Handle, id);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}

internal sealed record VideoChord(uint Modifiers, char Key)
{
    public static readonly Dictionary<uint, string> Options = new()
    {
        [3] = "Ctrl+Alt",
        [7] = "Shift+Ctrl+Alt",
        [6] = "Ctrl+Shift",
        [5] = "Alt+Shift",
        [1] = "Alt",
        [2] = "Ctrl"
    };
    public static readonly VideoChord Study = new(3, 'L');
    public static readonly VideoChord Follow = new(3, 'K');
    public bool Valid => Options.ContainsKey(Modifiers) && (char.IsAsciiLetterUpper(Key) || char.IsAsciiDigit(Key));
    public override string ToString() => $"{Options[Modifiers]}+{Key}";
}

internal sealed class VideoBindings(string? folder, Func<VideoChord, Action, IDisposable> register,
    Action study, Action follow) : IDisposable
{
    private sealed record Preferences(VideoChord Study, VideoChord Follow);
    private readonly string? file = folder == null ? null : Path.Combine(folder, "shortcuts.json");
    private Preferences saved = new(VideoChord.Study, VideoChord.Follow);
    private readonly IDisposable?[] registrations = new IDisposable?[2];
    public VideoChord Study { get; private set; } = VideoChord.Study;
    public VideoChord Follow { get; private set; } = VideoChord.Follow;
    public int StudyError { get; private set; }
    public int FollowError { get; private set; }

    public void Start()
    {
        if (file != null && File.Exists(file))
        {
            try
            {
                var value = JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(file));
                if (value is not { Study.Valid: true, Follow.Valid: true } || value.Study == value.Follow) throw new JsonException();
                saved = value;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            { throw new StudyException("无法读取视频快捷键，请在设置中重新指定。"); }
        }
        Study = saved.Study;
        Follow = saved.Follow;
        try { registrations[0] = register(Study, study); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1409 && Study == VideoChord.Study && Follow != new VideoChord(7, 'L'))
        {
            Study = new(7, 'L');
            try { registrations[0] = register(Study, study); }
            catch (Win32Exception error) { StudyError = error.NativeErrorCode; }
        }
        catch (Win32Exception ex) { StudyError = ex.NativeErrorCode; }
        try { registrations[1] = register(Follow, follow); }
        catch (Win32Exception ex) { FollowError = ex.NativeErrorCode; }
    }

    public void Change(bool reading, VideoChord chord)
    {
        if (!chord.Valid) throw new StudyException("请选择修饰键和一个字母或数字。");
        if (chord == (reading ? Follow : Study)) throw new StudyException("精读和跟看需要不同的快捷键。");
        int index = reading ? 0 : 1;
        if (chord == (reading ? Study : Follow) && registrations[index] != null) return;
        var next = reading ? saved with { Study = chord } : saved with { Follow = chord };
        if (next.Study == next.Follow) next = next with { Study = Study };
        IDisposable replacement;
        try { replacement = register(chord, reading ? study : follow); }
        catch (Win32Exception ex) { throw new StudyException($"{chord} 不可用（{ex.NativeErrorCode}），原快捷键未更改。"); }
        try
        {
            if (file != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                string temp = file + "." + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(next));
                    File.Move(temp, file, true);
                }
                finally { File.Delete(temp); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            replacement.Dispose();
            throw new StudyException("无法保存快捷键，原快捷键未更改。");
        }
        registrations[index]?.Dispose();
        registrations[index] = replacement;
        saved = next;
        if (reading) { Study = chord; StudyError = 0; }
        else { Follow = chord; FollowError = 0; }
    }

    public void Dispose()
    {
        foreach (var item in registrations) item?.Dispose();
    }
}
