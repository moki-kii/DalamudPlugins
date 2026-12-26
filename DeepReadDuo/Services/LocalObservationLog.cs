using System.Text;
using System.Text.Json;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

/// <summary>本机可选 JSONL 记录。只写脱敏观察快照；固定大小轮转，不联网。</summary>
public sealed class LocalObservationLog
{
    /// <summary>单段默认 4 MiB；逐段追加，写满后归档，不覆盖旧段。</summary>
    public const long DefaultMaxSegmentBytes = 4L * 1024 * 1024;
    /// <summary>默认保留 64 个归档段（另有当前段），磁盘上限约 260 MiB。</summary>
    public const int DefaultMaxArchives = 64;
    private readonly string _path;
    private readonly string _directory;
    private readonly long _maxBytes;
    private readonly int _maxArchives;
    private int _nextArchive = -1;
    private readonly JsonSerializerOptions _json = new() { WriteIndented = false };
    public string LastError { get; private set; } = "";
    public int WriteErrors {get;private set;}
    public int WrittenLines { get; private set; }
    public string CurrentPath => _path;
    public long MaxSegmentBytes => _maxBytes;
    public int MaxArchives => _maxArchives;

    public LocalObservationLog(string configDirectory, long maxBytes = DefaultMaxSegmentBytes, int maxArchives = DefaultMaxArchives)
    {
        if (maxBytes < 64) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        if (maxArchives < 1) throw new ArgumentOutOfRangeException(nameof(maxArchives));
        _path = Path.Combine(configDirectory, "observations.jsonl");
        _directory = configDirectory;
        _maxBytes = maxBytes;
        _maxArchives = maxArchives;
    }

    public bool Append(ObservationLogRecord record) => AppendSerialized(record);

    public bool AppendBatch(RunBatch batch) => AppendSerialized(batch);
    public bool AppendSession(ObservationLogSession record) => AppendSerialized(record);

    private readonly object writeLock=new();
    private bool AppendSerialized<T>(T record)
    {
        lock(writeLock) return Write(record);
    }
    private bool Write<T>(T record)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            var info = new FileInfo(_path);
            // 每段只追加；写满后另存为永不覆盖的递增段，保留整场开场，而不是把上一段反复覆盖。
            if (info.Exists && info.Length >= _maxBytes) Rotate();
            File.AppendAllText(_path, JsonSerializer.Serialize(record, _json) + Environment.NewLine, new UTF8Encoding(false));
            WrittenLines++;
            LastError = "";
            return true;
        }
        catch (Exception ex) { WriteErrors++; LastError = ex.GetType().Name + ": " + ex.Message; return false; }
    }

    private void Rotate()
    {
        if (_nextArchive < 0)
        {
            var existing = ListArchives();
            _nextArchive = existing.Count == 0 ? 1 : existing.Max() + 1;
        }
        var archive = Path.Combine(_directory, $"observations.{_nextArchive:D4}.jsonl");
        _nextArchive++;
        File.Move(_path, archive, false);
        // 磁盘占用有上限；仅当超过段数上限时移除最旧归档，当前场次靠后的归档仍保留。
        var archives = ListArchives();
        foreach (var old in archives.OrderBy(x => x).Take(Math.Max(0, archives.Count - _maxArchives)))
            File.Delete(Path.Combine(_directory, $"observations.{old:D4}.jsonl"));
    }

    private List<int> ListArchives()
    {
        var result = new List<int>();
        if (!Directory.Exists(_directory)) return result;
        const string prefix = "observations.";
        const string suffix = ".jsonl";
        foreach (var file in Directory.EnumerateFiles(_directory, "observations.*.jsonl"))
        {
            var name = Path.GetFileName(file);
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(suffix, StringComparison.Ordinal)) continue;
            var digits = name[prefix.Length..^suffix.Length];
            if (int.TryParse(digits, out var index) && index > 0) result.Add(index);
        }
        return result;
    }
}
