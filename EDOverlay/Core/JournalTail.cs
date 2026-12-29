using System.Buffers;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace EDOverlay.Core;

internal readonly record struct PanelStatus(bool Open, bool Docked)
{
    internal static PanelStatus Read(string folder)
    {
        try
        {
            using var file = JournalTail.Open(Path.Combine(folder, "Status.json"));
            if (file.Length is 0 or > 131072) return default;
            using var doc = JsonDocument.Parse(file);
            var e = doc.RootElement;
            return new(e.Num("GuiFocus") == 2, (e.Num("Flags") & 1) != 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { return default; }
    }
}

internal sealed class JournalTail(string folder)
{
    private JournalReducer state = new();
    private string? latest;
    private long position;
    private DateTime lastWrite;
    private long lastRev = -1;
    private byte[] buffer = new byte[128 * 1024];
    public GameState Game { get; private set; } = GameState.Empty;
    public int InvalidLines => state.InvalidLines;
    public static string DefaultFolder()
    {
        Guid savedGames = new("4c5c32ff-bb9d-43b0-b5b4-2d72e54eaaa4");
        string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games");
        if (SHGetKnownFolderPath(ref savedGames, 0, 0, out var ptr) == 0)
        {
            try { home = Marshal.PtrToStringUni(ptr) ?? home; }
            finally { Marshal.FreeCoTaskMem(ptr); }
        }
        return Path.Combine(home, "Frontier Developments", "Elite Dangerous");
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, nint token, out nint result);

    internal static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);

    // Every poll reads just the newly completed JSON lines. If the file rolls over, finish
    // the previous one first. Rebuild on truncation or replacement, including a commander swap.
    internal bool Poll(CancellationToken token = default)
    {
        if (!Directory.Exists(folder)) return Clear();
        var files = new DirectoryInfo(folder).GetFiles("Journal.*.log")
            .Where(x => x.Name.StartsWith("Journal.", StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0) return Clear();
        int start = latest == null ? 0 : Array.FindIndex(files, x => x.FullName == latest);
        if (start < 0 || (latest != null && (files[start].Length < position ||
            (files[start].Length == position && files[start].LastWriteTimeUtc != lastWrite))))
        {
            Reset();
            start = 0;
        }
        for (int i = start; i < files.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var f = files[i];
            if (f.FullName != latest) { position = 0; latest = f.FullName; }
            if (f.Length > position) Read(f.FullName, i < files.Length - 1, token);
            lastWrite = f.LastWriteTimeUtc;
        }
        if (lastRev == state.Revision) return false;
        Game = state.Snapshot();
        lastRev = state.Revision;
        return true;
    }

    private bool Clear()
    {
        if (latest == null) return false;
        Reset(); Game = GameState.Empty; return true;
    }
    private void Reset()
    {
        state = new(); latest = null; lastRev = -1; position = 0;
    }

    private void Read(string path, bool archived, CancellationToken token)
    {
        using var stream = Open(path);
        stream.Seek(position, SeekOrigin.Begin);
        int buffered = 0;
        bool skipping = false;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (buffered == buffer.Length)
            {
                if (buffer.Length < 4 * 1024 * 1024) Array.Resize(ref buffer, buffer.Length * 2);
                else { skipping = true; buffered = 0; }
            }
            int read = stream.Read(buffer, buffered, buffer.Length - buffered);
            if (read == 0) break;
            buffered += read;
            int start = 0;
            while (buffer.AsSpan(start, buffered - start).IndexOf((byte)'\n') is int n && n >= 0)
            {
                if (!skipping) state.Apply(buffer.AsSpan(start, n));
                skipping = false;
                start += n + 1;
            }
            buffered -= start;
            if (buffered > 0) Buffer.BlockCopy(buffer, start, buffer, 0, buffered);
            if (!skipping) position = stream.Position - buffered;
        }
        if (archived && buffered > 0 && !skipping)
        {
            state.Apply(buffer.AsSpan(0, buffered));
            position = stream.Position;
        }
    }
}
