using System.Threading.Channels;

namespace AutoGATE;

// Only immutable text crosses the framework thread boundary. Never queue game objects.
internal sealed class Diagnostics : IDisposable
{
    private readonly Channel<string> lines = Channel.CreateBounded<string>(512);
    private readonly Dictionary<string, (string Value, long At)> seen = new();
    private readonly Task worker;
    private readonly long limit;
    private string run = Guid.NewGuid().ToString("N")[..8];
    private long sequence;
    private (Gate Gate, long Interaction, string Text)? lastPrompt;
    private int dropped;
    private volatile string? error;
    public string FilePath { get; }
    public string? Error => error;
    public int Dropped => Volatile.Read(ref dropped);
    public bool Enabled { get; set; } = true;
    public long Slot { get; set; }

    public Diagnostics(string directory, long limit = 2 * 1024 * 1024)
    {
        FilePath = Path.Combine(directory, "AutoGATE.log");
        this.limit = limit;
        worker = Task.Run(WriteLoop);
    }

    public void Begin()
    {
        seen.Clear();
        lastPrompt = null;
        run = Guid.NewGuid().ToString("N")[..8];
        sequence = 0;
    }

    public void Event(string tag, string detail)
    {
        if (!Enabled) return;
        var message = detail.ReplaceLineEndings(" ");
        if (tag != "PROMPT_TEXT" && message.Length > 800) message = message[..800];
        if (!lines.Writer.TryWrite($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{run}/{++sequence}] slot={Slot} [{tag}] {message}"))
            Interlocked.Increment(ref dropped);
    }

    public void State(string tag, string value, int repeatSeconds = 30, string suffix = "")
    {
        if (!Enabled) return;
        var now = Environment.TickCount64;
        if (seen.TryGetValue(tag, out var last) && last.Value == value && now - last.At < repeatSeconds * 1000L)
            return;
        seen[tag] = (value, now);
        Event(tag, value + suffix);
    }

    // Only called inside the registration NPC ownership and proximity checks.
    public void RegistrationPrompt(Gate gate, long interaction, string text, bool matched)
    {
        if (!Enabled || lastPrompt == (gate, interaction, text)) return;
        lastPrompt = (gate, interaction, text);
        var raw = text.Replace("\\", "\\\\").Replace("\"", "\\\"")
            .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        Event("PROMPT_TEXT", $"gate={gate} matched={matched} length={text.Length} text=\"{raw}\"");
    }

    public void Failure(string where, Exception ex)
    {
        var root = ex.GetBaseException();
        Event("ERROR", $"{where} type={root.GetType().Name} hr={root.HResult:X8} method={root.TargetSite?.Name}");
    }

    private async Task WriteLoop()
    {
        await foreach (var line in lines.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length >= limit)
                {
                    if (File.Exists(FilePath + ".1")) File.Move(FilePath + ".1", FilePath + ".2", true);
                    File.Move(FilePath, FilePath + ".1", true);
                }
                File.AppendAllText(FilePath, line + Environment.NewLine);
                error = null;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name;
                Interlocked.Increment(ref dropped);
            }
        }
    }

    public void Dispose()
    {
        lines.Writer.TryComplete();
        worker.Wait(TimeSpan.FromSeconds(2));
    }
}
