using System.Text.Json;
using System.Text.Json.Serialization;

namespace BackloggdLogger.Core;

public sealed class StateStore(string path)
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new LenientEnumConverter() }
    };

    public bool RecoveredFromCorrupt { get; private set; }

    public bool LoadFailed { get; private set; }

    // Where an unreadable state file was moved, after a load that recovered from one.
    public string? BackupPath { get; private set; }

    public void MarkLoadFailed() => LoadFailed = true;

    // Bytes, not text: the serializer reads UTF-8 directly, without a second copy of the file as a string.
    byte[] ReadWithRetry()
    {
        try { return File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Thread.Sleep(200);
            return File.ReadAllBytes(path);
        }
    }

    // A file saved as UTF-16 or UTF-32 (by hand, in an editor) starts with one of these byte order marks.
    static bool IsUtf8(byte[] bytes) => bytes is not ([0xFF, 0xFE, ..] or [0xFE, 0xFF, ..] or [0, 0, 0xFE, 0xFF, ..]);

    // UTF-8 without its byte order mark, which File.ReadAllText used to drop.
    static ReadOnlySpan<byte> Utf8Span(byte[] bytes) =>
        bytes.AsSpan().StartsWith("﻿"u8) ? bytes.AsSpan(3) : bytes;

    // Read as File.ReadAllText reads it: the encoding its byte order mark names.
    static string Decoded(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    public AppState Load(DateTime? now = null)
    {
        var state = LoadFile();
        state.UpgradeJournal();
        state.PruneMissed(now ?? DateTime.Now);
        return state;
    }

    AppState LoadFile()
    {
        LoadFailed = false;
        if (!File.Exists(path)) return new AppState();
        try
        {
            var bytes = ReadWithRetry();
            var state = (IsUtf8(bytes)
                ? JsonSerializer.Deserialize<AppState>(Utf8Span(bytes), JsonOptions)
                : JsonSerializer.Deserialize<AppState>(Decoded(bytes), JsonOptions)) ?? new AppState();
            var fileTime = File.GetLastWriteTime(path);
            foreach (var g in state.Games.Values) g.FillAddedAt(fileTime);
            return state;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LoadFailed = true;
            return new AppState();
        }
        catch (JsonException)
        {
            var bad = Path.Combine(Path.GetDirectoryName(path)!, $"state.bad-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..6]}.json");
            File.Move(path, bad);
            RecoveredFromCorrupt = true;
            BackupPath = bad;
            return new AppState();
        }
    }

    // Writes the state now and returns once it is on disk; throws when it isn't. A background write still waiting is
    // dropped: it holds an older copy.
    public void Save(AppState state)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions);
        long seq;
        lock (_queue)
        {
            seq = ++_seq;
            _pending = null;
        }
        Write(bytes, seq);
    }

    // Copies the state now, on the caller's thread, and writes the copy to disk on a worker thread, so the caller
    // doesn't wait for the disk. Copies made faster than the disk takes them are merged: only the newest is written.
    public void SaveInBackground(AppState state)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions);
        lock (_queue)
        {
            _pending = bytes;
            _pendingSeq = ++_seq;
            if (_draining) return;
            _draining = true;
            _drain = Task.Run(Drain);
        }
    }

    // A background write that failed; the next save tries again with the newest copy.
    public Action<Exception>? BackgroundFailed { get; set; }

    // Waits until every background write has reached the disk (or failed), at most timeout.
    public bool Flush(TimeSpan? timeout = null)
    {
        var end = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (true)
        {
            Task drain;
            lock (_queue)
            {
                if (!_draining) return true;
                drain = _drain;
            }
            var left = end - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || !drain.Wait(left)) return false;
        }
    }

    readonly object _queue = new();
    readonly object _disk = new();
    byte[]? _pending;
    long _pendingSeq;
    long _seq;
    long _writtenSeq;
    bool _draining;
    Task _drain = Task.CompletedTask;

    void Drain()
    {
        while (true)
        {
            byte[] bytes;
            long seq;
            lock (_queue)
            {
                if (_pending is null)
                {
                    _draining = false;
                    return;
                }
                bytes = _pending;
                seq = _pendingSeq;
                _pending = null;
            }
            try { Write(bytes, seq); }
            catch (Exception ex)
            {
                try { BackgroundFailed?.Invoke(ex); }
                catch (Exception) { }
            }
        }
    }

    // One write at a time, and never an older copy over a newer one.
    void Write(byte[] bytes, long seq)
    {
        lock (_disk)
        {
            if (seq <= _writtenSeq) return;
            var target = LoadFailed ? Path.Combine(Path.GetDirectoryName(path)!, "state.recovered.json") : path;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = target + ".tmp";
            // Flushed to disk before the rename, so a power cut can't leave the new name on empty content.
            using (var file = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            File.Move(tmp, target, overwrite: true);
            _writtenSeq = seq;
        }
    }
}

// Enums are written as names and read from a name or number; an unknown value reads as the default, so one bad
// setting doesn't make the file unreadable. Nullable enums need their own converter to keep null as null.
sealed class LenientEnumConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum || Nullable.GetUnderlyingType(typeToConvert)?.IsEnum == true;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        Nullable.GetUnderlyingType(typeToConvert) is { } inner
            ? (JsonConverter)Activator.CreateInstance(typeof(OfNullable<>).MakeGenericType(inner))!
            : (JsonConverter)Activator.CreateInstance(typeof(Of<>).MakeGenericType(typeToConvert))!;

    // A [Flags] enum takes any combination of its named bits ("Icon, Source"); others only a named value.
    static bool Valid<T>(T v) where T : struct, Enum
    {
        if (!typeof(T).IsDefined(typeof(FlagsAttribute), false)) return Enum.IsDefined(v);
        var mask = Enum.GetValues<T>().Aggregate(0L, (m, x) => m | Convert.ToInt64(x));
        return (Convert.ToInt64(v) & ~mask) == 0;
    }

    static T? Parse<T>(ref Utf8JsonReader reader) where T : struct, Enum
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                var name = reader.GetString();
                return Enum.TryParse<T>(name, true, out var v) && !int.TryParse(name, out _) && Valid(v) ? v : null;
            case JsonTokenType.Number:
                return reader.TryGetInt32(out var n) && Valid((T)Enum.ToObject(typeof(T), n)) ? (T)Enum.ToObject(typeof(T), n) : null;
            default:
                reader.Skip();
                return null;
        }
    }

    // A plain enum reads null (and anything it lacks) as its default.
    sealed class Of<T> : JsonConverter<T> where T : struct, Enum
    {
        public override bool HandleNull => true;

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Parse<T>(ref reader) ?? default;

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }

    // A nullable enum keeps null as null, and reads a value it lacks as null too.
    sealed class OfNullable<T> : JsonConverter<T?> where T : struct, Enum
    {
        public override bool HandleNull => true;

        public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.Null ? null : Parse<T>(ref reader);

        public override void Write(Utf8JsonWriter writer, T? value, JsonSerializerOptions options)
        {
            if (value is { } v) writer.WriteStringValue(v.ToString());
            else writer.WriteNullValue();
        }
    }
}
