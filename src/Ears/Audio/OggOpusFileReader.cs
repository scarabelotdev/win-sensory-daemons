using Concentus;
using NAudio.Wave;

namespace Ears.Audio;

/// <summary>
/// Lightweight NAudio WaveStream decoder for RFC 7845 Ogg Opus files.
/// Supports instant seeking and reading files that are still actively being recorded.
/// </summary>
public sealed class OggOpusFileReader : WaveStream
{
    private const int SampleRate = 48000;
    private const int Channels = 2;
    private const int BytesPerSample = 2; // 16-bit PCM output
    private const int BlockAlignBytes = Channels * BytesPerSample;

    private readonly IOpusDecoder _decoder;
    private readonly List<byte[]> _audioPackets = new();
    private readonly short[] _decodeBuffer = new short[5760 * Channels];

    private int _currentPacketIndex;
    private byte[] _residualPcmBytes = Array.Empty<byte>();
    private int _residualOffset;
    private int _residualCount;
    private long _positionBytes;
    private readonly long _totalLengthBytes;

    public override WaveFormat WaveFormat { get; } = new WaveFormat(SampleRate, 16, Channels);
    public override long Length => _totalLengthBytes;

    public override long Position
    {
        get => _positionBytes;
        set
        {
            long clamped = Math.Clamp(value, 0, _totalLengthBytes);
            clamped -= clamped % BlockAlignBytes;
            _positionBytes = clamped;

            long targetFrame = clamped / BlockAlignBytes;
            // Each packet in our writer is 960 samples (20ms)
            int packetIdx = (int)(targetFrame / OggOpusFileWriter.FrameSamplesPerChannel);
            _currentPacketIndex = Math.Clamp(packetIdx, 0, _audioPackets.Count);
            _residualCount = 0;
            _residualOffset = 0;
            _decoder.ResetState();
        }
    }

    public OggOpusFileReader(string filePath)
    {
        _decoder = OpusCodecFactory.CreateDecoder(SampleRate, Channels);
        ParseOggPackets(filePath);
        long totalSamples = (long)_audioPackets.Count * OggOpusFileWriter.FrameSamplesPerChannel;
        _totalLengthBytes = totalSamples * BlockAlignBytes;
    }

    private void ParseOggPackets(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var br = new BinaryReader(fs);

        long len = fs.Length;
        int pageIndex = 0;

        while (fs.Position + 27 <= len)
        {
            byte[] magic = br.ReadBytes(4);
            if (magic.Length < 4 || magic[0] != 'O' || magic[1] != 'g' || magic[2] != 'g' || magic[3] != 'S')
                break;

            fs.Seek(22, SeekOrigin.Current); // Skip version(1), flags(1), granule(8), serial(4), seq(4), crc(4)
            int segmentsCount = br.ReadByte();
            if (fs.Position + segmentsCount > len)
                break;

            byte[] segmentTable = br.ReadBytes(segmentsCount);
            using var currentPacket = new MemoryStream(256);

            for (int i = 0; i < segmentsCount; i++)
            {
                int segLen = segmentTable[i];
                if (fs.Position + segLen > len)
                    break;

                byte[] segData = br.ReadBytes(segLen);
                currentPacket.Write(segData, 0, segData.Length);

                if (segLen < 255)
                {
                    if (pageIndex >= 2 && currentPacket.Length > 0)
                    {
                        _audioPackets.Add(currentPacket.ToArray());
                    }
                    currentPacket.SetLength(0);
                }
            }

            pageIndex++;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int totalRead = 0;

        while (totalRead < count)
        {
            if (_residualCount > 0)
            {
                int toCopy = Math.Min(count - totalRead, _residualCount);
                Buffer.BlockCopy(_residualPcmBytes, _residualOffset, buffer, offset + totalRead, toCopy);
                _residualOffset += toCopy;
                _residualCount -= toCopy;
                totalRead += toCopy;
                _positionBytes += toCopy;
                continue;
            }

            if (_currentPacketIndex >= _audioPackets.Count)
                break;

            byte[] packet = _audioPackets[_currentPacketIndex++];
            int decodedSamplesPerChannel = _decoder.Decode(
                packet.AsSpan(),
                _decodeBuffer.AsSpan(),
                OggOpusFileWriter.FrameSamplesPerChannel,
                false);

            if (decodedSamplesPerChannel <= 0)
                continue;

            int decodedBytes = decodedSamplesPerChannel * BlockAlignBytes;
            if (_residualPcmBytes.Length < decodedBytes)
                _residualPcmBytes = new byte[decodedBytes];

            Buffer.BlockCopy(_decodeBuffer, 0, _residualPcmBytes, 0, decodedBytes);
            _residualOffset = 0;
            _residualCount = decodedBytes;
        }

        return totalRead;
    }
}
