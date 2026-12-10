using System.Text;
using Concentus;
using Concentus.Enums;

namespace Ears.Audio;

/// <summary>
/// Ultra-lightweight, zero-external-process RFC 7845 Ogg Opus file writer.
/// Encodes 48kHz Stereo PCM in 20ms frames and flushes valid Ogg pages every 500ms.
/// </summary>
public sealed class OggOpusFileWriter : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;
    public const int FrameSamplesPerChannel = 960; // 20ms at 48kHz
    public const int FrameShortCount = FrameSamplesPerChannel * Channels; // 1920 shorts

    private static readonly uint[] CrcTable = BuildOggCrcTable();

    private readonly FileStream _stream;
    private readonly IOpusEncoder _encoder;
    private readonly uint _serialNumber;
    private uint _pageSequenceNumber;
    private long _granulePosition;

    private readonly short[] _pcmFrameBuffer = new short[FrameShortCount];
    private int _pcmFrameFill;

    private readonly byte[] _encodeOutputBuffer = new byte[4096];
    private readonly List<byte[]> _pendingPackets = new(32);
    private bool _disposed;

    public string FilePath { get; }
    public DateTime StartTime { get; }
    public long TotalSamplesWritten { get; private set; }
    public long BytesWritten => _stream.Length;
    public TimeSpan Duration => TimeSpan.FromSeconds((double)TotalSamplesWritten / SampleRate);

    public OggOpusFileWriter(string filePath, int bitrateKbps, DateTime? startTime = null)
    {
        FilePath = filePath;
        StartTime = startTime ?? DateTime.Now;

        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        // FileShare.ReadWrite allows playing/copying the file even while it is actively being recorded
        _stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 16384);

        _encoder = OpusCodecFactory.CreateEncoder(SampleRate, Channels, OpusApplication.OPUS_APPLICATION_AUDIO);
        _encoder.Bitrate = Math.Clamp(bitrateKbps, 16, 256) * 1000;
        _encoder.Complexity = 5; // Sweet spot: negligible CPU (<0.15%) and full perceptual quality
        _encoder.SignalType = OpusSignal.OPUS_SIGNAL_AUTO;
        _encoder.UseVBR = true;

        _serialNumber = (uint)(Random.Shared.Next(1, int.MaxValue));
        _granulePosition = 312; // Standard pre-skip offset

        WriteOpusHeadPage();
        WriteOpusTagsPage();
        _stream.Flush();
    }

    public void WriteSamples(ReadOnlySpan<short> interleavedStereoSamples)
    {
        if (_disposed) return;

        int offset = 0;
        int remaining = interleavedStereoSamples.Length;

        while (remaining > 0)
        {
            int needed = FrameShortCount - _pcmFrameFill;
            int toCopy = Math.Min(needed, remaining);

            interleavedStereoSamples.Slice(offset, toCopy).CopyTo(_pcmFrameBuffer.AsSpan(_pcmFrameFill));
            _pcmFrameFill += toCopy;
            offset += toCopy;
            remaining -= toCopy;

            if (_pcmFrameFill == FrameShortCount)
            {
                EncodeCurrentFrame();
                _pcmFrameFill = 0;
            }
        }
    }

    private void EncodeCurrentFrame()
    {
        int encodedLen = _encoder.Encode(_pcmFrameBuffer.AsSpan(), FrameSamplesPerChannel, _encodeOutputBuffer.AsSpan(), _encodeOutputBuffer.Length);
        if (encodedLen > 0)
        {
            byte[] packet = new byte[encodedLen];
            Buffer.BlockCopy(_encodeOutputBuffer, 0, packet, 0, encodedLen);
            _pendingPackets.Add(packet);

            _granulePosition += FrameSamplesPerChannel;
            TotalSamplesWritten += FrameSamplesPerChannel;

            // Flush 25 packets (500ms) once a 26th arrives so Dispose() always retains
            // at least 1 real Opus packet for the final EOS page (RFC 7845 forbids 0-byte packets).
            if (_pendingPackets.Count > 25)
            {
                var batch = _pendingPackets.GetRange(0, 25);
                _pendingPackets.RemoveRange(0, 25);
                long batchGranule = _granulePosition - ((long)_pendingPackets.Count * FrameSamplesPerChannel);
                WriteOggPage(batch, headerTypeFlag: 0x00, granulePos: batchGranule);
                bool flushDiskMeta = (_pageSequenceNumber % 8 == 0);
                _stream.Flush(flushDiskMeta);
            }
        }
    }

    private void WriteOpusHeadPage()
    {
        using var ms = new MemoryStream(19);
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        bw.Write(Encoding.ASCII.GetBytes("OpusHead"));
        bw.Write((byte)1);           // Version 1
        bw.Write((byte)Channels);    // 2 channels
        bw.Write((ushort)312);       // Pre-skip (312 samples @ 48kHz)
        bw.Write((uint)SampleRate);  // 48000 Hz
        bw.Write((short)0);          // Output gain 0 dB
        bw.Write((byte)0);           // Channel mapping family 0 (RTP/Stereo)
        bw.Flush();

        WriteOggPage(new List<byte[]> { ms.ToArray() }, headerTypeFlag: 0x02, granulePos: 0);
    }

    private void WriteOpusTagsPage()
    {
        byte[] vendor = Encoding.UTF8.GetBytes("Ears 24/7 Audio Blackbox");
        byte[] comment = Encoding.UTF8.GetBytes($"TITLE=Ears {StartTime:yyyy-MM-dd HH:mm:ss}");

        using var ms = new MemoryStream(64);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write(Encoding.ASCII.GetBytes("OpusTags"));
        bw.Write((uint)vendor.Length);
        bw.Write(vendor);
        bw.Write((uint)1); // 1 comment tag
        bw.Write((uint)comment.Length);
        bw.Write(comment);
        bw.Flush();

        WriteOggPage(new List<byte[]> { ms.ToArray() }, headerTypeFlag: 0x00, granulePos: 0);
    }

    private void FlushPendingPackets(bool isEndOfStream)
    {
        if (_pendingPackets.Count == 0 && !isEndOfStream)
            return;

        byte flag = isEndOfStream ? (byte)0x04 : (byte)0x00;
        WriteOggPage(_pendingPackets, flag, _granulePosition);
        _pendingPackets.Clear();
        // Flush to OS cache every 500ms, and update NTFS directory metadata every ~4s
        bool flushDiskMeta = isEndOfStream || (_pageSequenceNumber % 8 == 0);
        _stream.Flush(flushDiskMeta);
    }

    private void WriteOggPage(List<byte[]> packets, byte headerTypeFlag, long granulePos)
    {
        // Build segment table
        var segmentTable = new List<byte>(packets.Count * 2);
        int payloadSize = 0;

        foreach (byte[] pkt in packets)
        {
            int len = pkt.Length;
            payloadSize += len;
            while (len >= 255)
            {
                segmentTable.Add(255);
                len -= 255;
            }
            segmentTable.Add((byte)len);
        }

        // RFC 7845 §3.1: never emit a 0-byte Opus packet (segmentTable.Add(0)).
        // An empty EOS page (if Dispose is ever called with 0 audio frames) uses page_segments = 0.

        int headerSize = 27 + segmentTable.Count;
        int totalPageSize = headerSize + payloadSize;
        byte[] page = new byte[totalPageSize];

        // "OggS" capture pattern
        page[0] = (byte)'O';
        page[1] = (byte)'g';
        page[2] = (byte)'g';
        page[3] = (byte)'S';
        page[4] = 0; // stream_structure_version
        page[5] = headerTypeFlag;

        // granule_position (8 bytes LE)
        BitConverter.TryWriteBytes(page.AsSpan(6, 8), granulePos);
        // bitstream_serial_number (4 bytes LE)
        BitConverter.TryWriteBytes(page.AsSpan(14, 4), _serialNumber);
        // page_sequence_number (4 bytes LE)
        BitConverter.TryWriteBytes(page.AsSpan(18, 4), _pageSequenceNumber++);
        // CRC_checksum at 22..25 (initially 0)
        // page_segments count at 26
        page[26] = (byte)segmentTable.Count;

        for (int i = 0; i < segmentTable.Count; i++)
        {
            page[27 + i] = segmentTable[i];
        }

        int writeOffset = headerSize;
        foreach (byte[] pkt in packets)
        {
            Buffer.BlockCopy(pkt, 0, page, writeOffset, pkt.Length);
            writeOffset += pkt.Length;
        }

        uint crc = ComputeOggCrc(page);
        BitConverter.TryWriteBytes(page.AsSpan(22, 4), crc);

        _stream.Write(page, 0, page.Length);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            if (_pcmFrameFill > 0)
            {
                Array.Clear(_pcmFrameBuffer, _pcmFrameFill, FrameShortCount - _pcmFrameFill);
                EncodeCurrentFrame();
                _pcmFrameFill = 0;
            }

            FlushPendingPackets(isEndOfStream: true);
        }
        catch
        {
            // Ignore errors on final flush
        }
        finally
        {
            _stream.Dispose();
        }
    }

    private static uint[] BuildOggCrcTable()
    {
        uint[] table = new uint[256];
        const uint poly = 0x04C11DB7;
        for (uint i = 0; i < 256; i++)
        {
            uint r = i << 24;
            for (int j = 0; j < 8; j++)
            {
                if ((r & 0x80000000) != 0)
                    r = (r << 1) ^ poly;
                else
                    r <<= 1;
            }
            table[i] = r;
        }
        return table;
    }

    private static uint ComputeOggCrc(ReadOnlySpan<byte> data)
    {
        uint crc = 0;
        for (int i = 0; i < data.Length; i++)
        {
            crc = (crc << 8) ^ CrcTable[((crc >> 24) & 0xFF) ^ data[i]];
        }
        return crc;
    }
}
