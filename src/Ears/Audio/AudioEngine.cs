using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Ears.Audio;

public enum EngineState
{
    Recording,
    ArmedStandby, // Listening in RAM with Pre-Roll Buffer (Zero-Loss Silence Skip)
    Paused
}

public sealed record RecordingItem(
    string FilePath,
    string FileName,
    DateTime StartTime,
    DateTime EndTime,
    long SizeBytes,
    bool IsActive);

public sealed class AudioEngine : IDisposable
{
    private const int TargetSampleRate = 48000;
    private const int FrameSamplesPerChannel = 960; // 20ms @ 48kHz
    private const int FrameStereoShorts = FrameSamplesPerChannel * 2; // 1920 interleaved shorts
    private const float SilenceThreshold = 0.00015f; // ~ -76.5 dBFS (catches whispers and faint notifications)
    private const int PreRollLeadInFrames = 125; // 2.5 seconds (125 * 20ms) of lead-in dumped before first sound

    private readonly AppConfig _config;
    private readonly object _stateLock = new();

    private WasapiLoopbackCapture? _loopbackCapture;
    private WasapiCapture? _micCapture;
    private string _currentRenderDeviceId = string.Empty;
    private string _currentMicDeviceId = string.Empty;
    public string CurrentRenderDeviceName { get; private set; } = "Padrão do Sistema";
    public string CurrentMicDeviceName { get; private set; } = "Nenhum";

    // Lock-protected stereo float queues @ 48kHz
    private readonly object _pcBufferLock = new();
    private readonly float[] _pcRing = new float[TargetSampleRate * 2 * 4]; // 4 sec ring buffer
    private int _pcReadPos;
    private int _pcWritePos;
    private int _pcAvailable;

    private readonly object _micBufferLock = new();
    private readonly float[] _micRing = new float[TargetSampleRate * 2 * 4];
    private int _micReadPos;
    private int _micWritePos;
    private int _micAvailable;

    // Pre-roll circular buffer in RAM for Zero-Loss Silence Skip
    private readonly short[][] _preRollPcFrames = new short[PreRollLeadInFrames][];
    private readonly short[][] _preRollMicFrames = new short[PreRollLeadInFrames][];
    private int _preRollWriteIndex;
    private int _preRollFilledCount;

    // Active writers
    private OggOpusFileWriter? _mainWriter;
    private OggOpusFileWriter? _separateMicWriter;
    private DateTime _currentChunkStart;
    private DateTime _lastSoundDetectedUtc = DateTime.UtcNow;

    // Real-time metering (0.0 .. 1.0)
    private volatile float _pcPeakLevel;
    private volatile float _micPeakLevel;
    public float PcPeakLevel => _pcPeakLevel;
    public float MicPeakLevel => _micPeakLevel;

    public EngineState State { get; private set; } = EngineState.ArmedStandby;
    public bool IsPaused { get; private set; }

    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _workerThread;
    private bool _disposed;

    public event Action? OnRecordingListChanged;

    public AudioEngine(AppConfig config)
    {
        _config = config;

        for (int i = 0; i < PreRollLeadInFrames; i++)
        {
            _preRollPcFrames[i] = new short[FrameStereoShorts];
            _preRollMicFrames[i] = new short[FrameStereoShorts];
        }

        InitializeCaptures();

        State = _config.SmartSilenceZeroLoss ? EngineState.ArmedStandby : EngineState.Recording;

        _workerThread = new Thread(AudioWorkerLoop)
        {
            Name = "Ears-20ms-AudioEngine",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal
        };
        _workerThread.Start();
    }

    public TimeSpan CurrentChunkElapsed
    {
        get
        {
            lock (_stateLock)
            {
                return _mainWriter?.Duration ?? TimeSpan.Zero;
            }
        }
    }

    public long CurrentChunkBytes
    {
        get
        {
            lock (_stateLock)
            {
                long b = _mainWriter?.BytesWritten ?? 0;
                if (_separateMicWriter != null)
                    b += _separateMicWriter.BytesWritten;
                return b;
            }
        }
    }

    public string? CurrentFilePath
    {
        get
        {
            lock (_stateLock)
            {
                return _mainWriter?.FilePath;
            }
        }
    }

    public void SetPaused(bool paused)
    {
        lock (_stateLock)
        {
            if (IsPaused == paused) return;
            IsPaused = paused;
            if (paused)
            {
                CloseActiveWriters();
                State = EngineState.Paused;
            }
            else
            {
                State = _config.SmartSilenceZeroLoss ? EngineState.ArmedStandby : EngineState.Recording;
                _lastSoundDetectedUtc = DateTime.UtcNow;
            }
        }
        OnRecordingListChanged?.Invoke();
    }

    public void UpdateConfigAndRestartChunk()
    {
        lock (_stateLock)
        {
            InitializeCaptures();
            if (_mainWriter != null)
            {
                CloseActiveWriters();
                if (!IsPaused && !_config.SmartSilenceZeroLoss)
                {
                    OpenNewWriters(DateTime.Now);
                }
                else if (!IsPaused)
                {
                    State = EngineState.ArmedStandby;
                }
            }
            else if (!IsPaused)
            {
                State = _config.SmartSilenceZeroLoss ? EngineState.ArmedStandby : EngineState.Recording;
            }
        }
        OnRecordingListChanged?.Invoke();
    }

    /// <summary>
    /// Immediately flushes and closes the current recording chunk so the user can play/share it right away.
    /// </summary>
    public string? SplitAndSaveNow()
    {
        string? savedPath;
        lock (_stateLock)
        {
            savedPath = _mainWriter?.FilePath;
            CloseActiveWriters();
            if (!IsPaused)
            {
                if (!_config.SmartSilenceZeroLoss)
                {
                    OpenNewWriters(DateTime.Now);
                }
                else
                {
                    State = EngineState.ArmedStandby;
                }
            }
        }
        OnRecordingListChanged?.Invoke();
        return savedPath;
    }

    private void InitializeCaptures()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();

            // 1. Setup PC Loopback Capture
            if (enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                var renderDev = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                if (renderDev.ID != _currentRenderDeviceId || _loopbackCapture == null)
                {
                    StopLoopbackCapture();
                    _currentRenderDeviceId = renderDev.ID;
                    CurrentRenderDeviceName = renderDev.FriendlyName;

                    _loopbackCapture = new WasapiLoopbackCapture(renderDev);
                    _loopbackCapture.DataAvailable += OnLoopbackDataAvailable;
                    _loopbackCapture.StartRecording();
                }
            }

            // 2. Setup Microphone Capture (if enabled)
            if (_config.MicMode != MicRecordingMode.Off)
            {
                if (enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Communications) ||
                    enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia))
                {
                    var micDev = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications)
                              ?? enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);

                    if (micDev.ID != _currentMicDeviceId || _micCapture == null)
                    {
                        StopMicCapture();
                        _currentMicDeviceId = micDev.ID;
                        CurrentMicDeviceName = micDev.FriendlyName;

                        _micCapture = new WasapiCapture(micDev, true, 20);
                        _micCapture.DataAvailable += OnMicDataAvailable;
                        _micCapture.StartRecording();
                    }
                }
            }
            else
            {
                StopMicCapture();
                _currentMicDeviceId = string.Empty;
                CurrentMicDeviceName = "Desativado";
            }
        }
        catch
        {
            // Audio endpoint temporarily unavailable (e.g. unplugging headset)
        }
    }

    private void StopLoopbackCapture()
    {
        if (_loopbackCapture == null) return;
        try
        {
            _loopbackCapture.DataAvailable -= OnLoopbackDataAvailable;
            _loopbackCapture.StopRecording();
            _loopbackCapture.Dispose();
        }
        catch { }
        _loopbackCapture = null;
    }

    private void StopMicCapture()
    {
        if (_micCapture == null) return;
        try
        {
            _micCapture.DataAvailable -= OnMicDataAvailable;
            _micCapture.StopRecording();
            _micCapture.Dispose();
        }
        catch { }
        _micCapture = null;
    }

    private void OnLoopbackDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0 || _loopbackCapture == null) return;
        EnqueueConvertedStereoFloat(e.Buffer, e.BytesRecorded, _loopbackCapture.WaveFormat, _pcRing, _pcBufferLock, ref _pcWritePos, ref _pcReadPos, ref _pcAvailable);
    }

    private void OnMicDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0 || _micCapture == null) return;
        EnqueueConvertedStereoFloat(e.Buffer, e.BytesRecorded, _micCapture.WaveFormat, _micRing, _micBufferLock, ref _micWritePos, ref _micReadPos, ref _micAvailable);
    }

    private static void EnqueueConvertedStereoFloat(
        byte[] buffer,
        int bytesRecorded,
        WaveFormat fmt,
        float[] ring,
        object lockObj,
        ref int writePos,
        ref int readPos,
        ref int available)
    {
        int channels = fmt.Channels;
        int bytesPerSample = fmt.BitsPerSample / 8;
        if (channels <= 0 || bytesPerSample <= 0) return;

        int frameSize = channels * bytesPerSample;
        int inputFrames = bytesRecorded / frameSize;
        if (inputFrames <= 0) return;

        bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat
                    || (fmt is WaveFormatExtensible ext && ext.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));

        double ratio = (double)fmt.SampleRate / TargetSampleRate;
        int outputFrames = (int)Math.Ceiling(inputFrames / ratio);

        lock (lockObj)
        {
            int ringLen = ring.Length;
            for (int outIdx = 0; outIdx < outputFrames; outIdx++)
            {
                int srcFrame = Math.Min((int)(outIdx * ratio), inputFrames - 1);
                int byteOffset = srcFrame * frameSize;

                float left = ReadSampleAsFloat(buffer, byteOffset, bytesPerSample, isFloat);
                float right = channels >= 2
                    ? ReadSampleAsFloat(buffer, byteOffset + bytesPerSample, bytesPerSample, isFloat)
                    : left;

                if (available + 2 > ringLen)
                {
                    // Drop oldest stereo frame if ring is full
                    readPos = (readPos + 2) % ringLen;
                    available -= 2;
                }

                ring[writePos] = left;
                ring[(writePos + 1) % ringLen] = right;
                writePos = (writePos + 2) % ringLen;
                available += 2;
            }
        }
    }

    private static float ReadSampleAsFloat(byte[] buffer, int offset, int bytesPerSample, bool isFloat)
    {
        if (isFloat && bytesPerSample == 4)
            return BitConverter.ToSingle(buffer, offset);
        if (bytesPerSample == 2)
            return BitConverter.ToInt16(buffer, offset) / 32768f;
        if (bytesPerSample == 4)
            return BitConverter.ToInt32(buffer, offset) / 2147483648f;
        return 0f;
    }

    private void DequeueFrame(float[] destStereo, float[] ring, object lockObj, ref int readPos, ref int available, float gain, out float peak)
    {
        peak = 0f;
        lock (lockObj)
        {
            int ringLen = ring.Length;
            int toRead = Math.Min(destStereo.Length, available);
            for (int i = 0; i < toRead; i++)
            {
                float s = Math.Clamp(ring[readPos] * gain, -1f, 1f);
                readPos = (readPos + 1) % ringLen;
                destStereo[i] = s;
                float abs = MathF.Abs(s);
                if (abs > peak) peak = abs;
            }
            available -= toRead;

            for (int i = toRead; i < destStereo.Length; i++)
            {
                destStereo[i] = 0f;
            }
        }
    }

    private void AudioWorkerLoop()
    {
        try
        {
            AudioWorkerLoopCore();
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(Path.Combine(AppConfig.BaseDir, "worker_error.log"), ex.ToString()); } catch { }
        }
    }

    private void AudioWorkerLoopCore()
    {
        float[] pcFloatFrame = new float[FrameStereoShorts];
        float[] micFloatFrame = new float[FrameStereoShorts];
        short[] pcShortFrame = new short[FrameStereoShorts];
        short[] micShortFrame = new short[FrameStereoShorts];
        short[] mixedShortFrame = new short[FrameStereoShorts];

        var sw = Stopwatch.StartNew();
        long nextTickMs = 20;
        int tickCounter = 0;

        while (!_cts.IsCancellationRequested)
        {
            long nowMs = sw.ElapsedMilliseconds;
            if (nowMs < nextTickMs)
            {
                int sleepMs = (int)(nextTickMs - nowMs);
                if (sleepMs > 1)
                    Thread.Sleep(sleepMs - 1);
                continue;
            }
            nextTickMs += 20;
            if (nowMs - nextTickMs > 200)
                nextTickMs = nowMs + 20;

            tickCounter++;
            // Check for audio device hot-swap every 4 seconds (200 ticks)
            if (tickCounter % 200 == 0)
            {
                lock (_stateLock)
                {
                    InitializeCaptures();
                }
            }

            DequeueFrame(pcFloatFrame, _pcRing, _pcBufferLock, ref _pcReadPos, ref _pcAvailable, _config.PcGain, out float pcPeak);

            float micPeak = 0f;
            if (_config.MicMode != MicRecordingMode.Off)
            {
                DequeueFrame(micFloatFrame, _micRing, _micBufferLock, ref _micReadPos, ref _micAvailable, _config.MicGain, out micPeak);
            }
            else
            {
                Array.Clear(micFloatFrame, 0, micFloatFrame.Length);
            }

            // Smooth meter decay for UI
            _pcPeakLevel = Math.Max(pcPeak, _pcPeakLevel * 0.88f);
            _micPeakLevel = Math.Max(micPeak, _micPeakLevel * 0.88f);

            ConvertFloatToShorts(pcFloatFrame, pcShortFrame);
            if (_config.MicMode != MicRecordingMode.Off)
            {
                ConvertFloatToShorts(micFloatFrame, micShortFrame);
            }

            bool hasAudioSignal = pcPeak > SilenceThreshold || (_config.MicMode != MicRecordingMode.Off && micPeak > SilenceThreshold);

            lock (_stateLock)
            {
                if (IsPaused)
                    continue;

                if (hasAudioSignal)
                {
                    _lastSoundDetectedUtc = DateTime.UtcNow;
                }

                // If we are in ArmedStandby, store in RAM Pre-Roll and trigger immediately on sound
                if (_mainWriter == null)
                {
                    if (_config.SmartSilenceZeroLoss && !hasAudioSignal)
                    {
                        State = EngineState.ArmedStandby;
                        StoreFrameInPreRoll(pcShortFrame, micShortFrame);
                        continue;
                    }

                    // Sound detected (or continuous 24/7 mode enabled)! Open file and flush pre-roll first
                    DateTime startStamp = DateTime.Now.AddMilliseconds(-(_preRollFilledCount * 20));
                    OpenNewWriters(startStamp);
                    FlushPreRollToWriters(mixedShortFrame);
                }

                // Write current 20ms frame to active writer(s)
                WriteFrameToActiveWriters(pcShortFrame, micShortFrame, mixedShortFrame);

                // Check 6-minute chunk rotation
                int targetSeconds = Math.Max(30, _config.ChunkDurationSeconds);
                if (_mainWriter != null && _mainWriter.Duration.TotalSeconds >= targetSeconds)
                {
                    CloseActiveWriters();
                    if (!_config.SmartSilenceZeroLoss || hasAudioSignal)
                    {
                        OpenNewWriters(DateTime.Now);
                    }
                    else
                    {
                        State = EngineState.ArmedStandby;
                    }
                    OnRecordingListChanged?.Invoke();
                    continue;
                }

                // Check Smart Silence Hold timeout (e.g. 90s of continuous digital silence)
                if (_config.SmartSilenceZeroLoss &&
                    (DateTime.UtcNow - _lastSoundDetectedUtc).TotalSeconds >= _config.SilenceHoldSeconds)
                {
                    CloseActiveWriters();
                    State = EngineState.ArmedStandby;
                    OnRecordingListChanged?.Invoke();
                }
            }
        }
    }

    private void StoreFrameInPreRoll(short[] pcShort, short[] micShort)
    {
        Buffer.BlockCopy(pcShort, 0, _preRollPcFrames[_preRollWriteIndex], 0, FrameStereoShorts * sizeof(short));
        if (_config.MicMode != MicRecordingMode.Off)
        {
            Buffer.BlockCopy(micShort, 0, _preRollMicFrames[_preRollWriteIndex], 0, FrameStereoShorts * sizeof(short));
        }

        _preRollWriteIndex = (_preRollWriteIndex + 1) % PreRollLeadInFrames;
        if (_preRollFilledCount < PreRollLeadInFrames)
            _preRollFilledCount++;
    }

    private void FlushPreRollToWriters(short[] mixedScratch)
    {
        if (_preRollFilledCount == 0 || _mainWriter == null) return;

        int startIdx = (_preRollWriteIndex - _preRollFilledCount + PreRollLeadInFrames) % PreRollLeadInFrames;
        for (int i = 0; i < _preRollFilledCount; i++)
        {
            int idx = (startIdx + i) % PreRollLeadInFrames;
            WriteFrameToActiveWriters(_preRollPcFrames[idx], _preRollMicFrames[idx], mixedScratch);
        }

        _preRollFilledCount = 0;
        _preRollWriteIndex = 0;
    }

    private void WriteFrameToActiveWriters(short[] pcShort, short[] micShort, short[] mixedScratch)
    {
        if (_mainWriter == null) return;

        if (_config.MicMode == MicRecordingMode.Mixed)
        {
            for (int i = 0; i < FrameStereoShorts; i++)
            {
                int sum = pcShort[i] + micShort[i];
                mixedScratch[i] = (short)Math.Clamp(sum, short.MinValue, short.MaxValue);
            }
            _mainWriter.WriteSamples(mixedScratch);
        }
        else if (_config.MicMode == MicRecordingMode.SeparateTrack)
        {
            _mainWriter.WriteSamples(pcShort);
            _separateMicWriter?.WriteSamples(micShort);
        }
        else
        {
            _mainWriter.WriteSamples(pcShort);
        }
    }

    private static void ConvertFloatToShorts(float[] src, short[] dst)
    {
        for (int i = 0; i < src.Length; i++)
        {
            float clamped = Math.Clamp(src[i], -1f, 1f);
            dst[i] = (short)(clamped * 32767f);
        }
    }

    private void OpenNewWriters(DateTime timestamp)
    {
        CloseActiveWriters();

        string dayFolder = Path.Combine(_config.RecordingsFolder, timestamp.ToString("yyyy-MM-dd"));
        Directory.CreateDirectory(dayFolder);

        string baseName = timestamp.ToString("HH-mm-ss");
        _currentChunkStart = timestamp;

        if (_config.MicMode == MicRecordingMode.SeparateTrack)
        {
            string pcPath = GetUniquePath(dayFolder, $"{baseName}_pc.ogg");
            string micPath = GetUniquePath(dayFolder, $"{baseName}_mic.ogg");
            _mainWriter = new OggOpusFileWriter(pcPath, _config.BitrateKbps, timestamp);
            _separateMicWriter = new OggOpusFileWriter(micPath, _config.BitrateKbps, timestamp);
        }
        else
        {
            string suffix = _config.MicMode == MicRecordingMode.Mixed ? "_mix.ogg" : ".ogg";
            string mainPath = GetUniquePath(dayFolder, $"{baseName}{suffix}");
            _mainWriter = new OggOpusFileWriter(mainPath, _config.BitrateKbps, timestamp);
        }

        State = EngineState.Recording;
        OnRecordingListChanged?.Invoke();
    }

    private static string GetUniquePath(string folder, string fileName)
    {
        string full = Path.Combine(folder, fileName);
        if (!File.Exists(full)) return full;

        string nameNoExt = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        int counter = 2;
        while (true)
        {
            string candidate = Path.Combine(folder, $"{nameNoExt}_{counter}{ext}");
            if (!File.Exists(candidate)) return candidate;
            counter++;
        }
    }

    private void CloseActiveWriters()
    {
        try { _mainWriter?.Dispose(); } catch { }
        try { _separateMicWriter?.Dispose(); } catch { }
        _mainWriter = null;
        _separateMicWriter = null;
    }

    public List<RecordingItem> GetRecentRecordings(int maxCount = 40)
    {
        var items = new List<RecordingItem>();
        try
        {
            if (!Directory.Exists(_config.RecordingsFolder))
                return items;

            string? activeMain = _mainWriter?.FilePath;
            string? activeMic = _separateMicWriter?.FilePath;

            var files = new DirectoryInfo(_config.RecordingsFolder)
                .EnumerateFiles("*.ogg", SearchOption.AllDirectories)
                .OrderByDescending(f => f.CreationTimeUtc)
                .Take(maxCount);

            foreach (var fi in files)
            {
                bool isMainActive = string.Equals(fi.FullName, activeMain, StringComparison.OrdinalIgnoreCase);
                bool isMicActive = string.Equals(fi.FullName, activeMic, StringComparison.OrdinalIgnoreCase);
                bool isActive = isMainActive || isMicActive;

                long sizeBytes = isMainActive
                    ? (_mainWriter?.BytesWritten ?? fi.Length)
                    : isMicActive
                        ? (_separateMicWriter?.BytesWritten ?? fi.Length)
                        : fi.Length;

                items.Add(new RecordingItem(
                    fi.FullName,
                    $"{fi.Directory?.Name}/{fi.Name}",
                    fi.CreationTime,
                    isActive ? DateTime.Now : fi.LastWriteTime,
                    sizeBytes,
                    isActive));
            }
        }
        catch { }

        return items;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _cts.Cancel();
        try { _workerThread.Join(1500); } catch { }

        lock (_stateLock)
        {
            StopLoopbackCapture();
            StopMicCapture();
            CloseActiveWriters();
        }
        _cts.Dispose();
    }
}
