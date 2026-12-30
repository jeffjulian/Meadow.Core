using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Meadow;

/// <summary>
/// Writes a Motion JPEG AVI container for MJPEG frames produced by a V4L2 USB camera.
/// </summary>
internal sealed class MjpegAviWriter : IDisposable
{
    private const uint AvifHasIndex = 0x00000010;
    private const uint AvifIsInterleaved = 0x00000100;
    private const uint AvifKeyFrameFlag = 0x00000010;
    private const uint MjpegFourCc = 0x47504A4D; // 'M','J','P','G'

    private readonly Stream _stream;
    private readonly BinaryWriter _writer;
    private readonly int _width;
    private readonly int _height;
    private readonly uint _frameRateScale;
    private readonly uint _frameRateRate;
    private readonly List<FrameIndexEntry> _index = new();
    private readonly long _riffSizePosition;
    private readonly long _avihMicrosecondsPerFramePosition;
    private readonly long _avihMaxBytesPerSecondPosition;
    private readonly long _avihTotalFramesPosition;
    private readonly long _avihSuggestedBufferSizePosition;
    private readonly long _moviListSizePosition;
    private readonly long _moviDataStart;
    private readonly long _strhLengthPosition;
    private readonly long _strhSuggestedBufferSizePosition;

    private int _frameCount;
    private long _frameBytes;
    private int _largestFrameBytes;
    private bool _finished;
    private bool _disposed;

    public MjpegAviWriter(Stream stream, int width, int height, uint frameRateScale, uint frameRateRate)
    {
        ArgumentNullException.ThrowIfNull(stream);

        if (!stream.CanWrite || !stream.CanSeek)
        {
            throw new ArgumentException("The AVI output stream must be writable and seekable.", nameof(stream));
        }

        if (width <= 0 || width > short.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(width),
                width,
                $"AVI width must be between 1 and {short.MaxValue} pixels.");
        }

        if (height <= 0 || height > short.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(height),
                height,
                $"AVI height must be between 1 and {short.MaxValue} pixels.");
        }

        if (frameRateScale == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameRateScale), frameRateScale, "Frame rate scale must be positive.");
        }

        if (frameRateRate == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameRateRate), frameRateRate, "Frame rate rate must be positive.");
        }

        _stream = stream;
        _writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        _width = width;
        _height = height;
        _frameRateScale = frameRateScale;
        _frameRateRate = frameRateRate;

        WriteFourCc("RIFF");
        _riffSizePosition = _stream.Position;
        _writer.Write(0u);
        WriteFourCc("AVI ");

        WriteFourCc("LIST");
        _writer.Write(192u);
        WriteFourCc("hdrl");

        WriteFourCc("avih");
        _writer.Write(56u);
        _avihMicrosecondsPerFramePosition = _stream.Position;
        _writer.Write(0u);
        _avihMaxBytesPerSecondPosition = _stream.Position;
        _writer.Write(0u);
        _writer.Write(0u); // dwPaddingGranularity
        _writer.Write(AvifHasIndex | AvifIsInterleaved);
        _avihTotalFramesPosition = _stream.Position;
        _writer.Write(0u);
        _writer.Write(0u); // dwInitialFrames
        _writer.Write(1u); // dwStreams
        _avihSuggestedBufferSizePosition = _stream.Position;
        _writer.Write(0u);
        _writer.Write((uint)_width);
        _writer.Write((uint)_height);
        _writer.Write(0u);
        _writer.Write(0u);
        _writer.Write(0u);
        _writer.Write(0u);

        WriteFourCc("LIST");
        _writer.Write(116u);
        WriteFourCc("strl");

        WriteFourCc("strh");
        _writer.Write(56u);
        WriteFourCc("vids");
        WriteFourCc("MJPG");
        _writer.Write(0u); // dwFlags
        _writer.Write((ushort)0); // wPriority
        _writer.Write((ushort)0); // wLanguage
        _writer.Write(0u); // dwInitialFrames
        _writer.Write(_frameRateScale);
        _writer.Write(_frameRateRate);
        _writer.Write(0u); // dwStart
        _strhLengthPosition = _stream.Position;
        _writer.Write(0u);
        _strhSuggestedBufferSizePosition = _stream.Position;
        _writer.Write(0u);
        _writer.Write(uint.MaxValue); // dwQuality: default
        _writer.Write(0u); // dwSampleSize
        _writer.Write((short)0); // rcFrame.left
        _writer.Write((short)0); // rcFrame.top
        _writer.Write((short)_width); // rcFrame.right
        _writer.Write((short)_height); // rcFrame.bottom

        WriteFourCc("strf");
        _writer.Write(40u);
        _writer.Write(40u); // biSize
        _writer.Write(_width);
        _writer.Write(_height);
        _writer.Write((ushort)1); // biPlanes
        _writer.Write((ushort)24); // biBitCount
        _writer.Write(MjpegFourCc); // biCompression
        _writer.Write(checked((uint)((long)_width * _height * 3))); // biSizeImage
        _writer.Write(0); // biXPelsPerMeter
        _writer.Write(0); // biYPelsPerMeter
        _writer.Write(0u); // biClrUsed
        _writer.Write(0u); // biClrImportant

        WriteFourCc("LIST");
        _moviListSizePosition = _stream.Position;
        _writer.Write(0u);
        _moviDataStart = _stream.Position;
        WriteFourCc("movi");
    }

    public void WriteFrame(byte[] frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_finished)
        {
            throw new InvalidOperationException("Cannot write frames after the AVI recording has been finished.");
        }

        if (frame.Length == 0)
        {
            throw new ArgumentException("AVI frame data must not be empty.", nameof(frame));
        }

        var chunkHeaderPosition = _stream.Position;
        var relativeOffset = checked((uint)(chunkHeaderPosition - _moviDataStart));

        WriteFourCc("00dc");
        _writer.Write(checked((uint)frame.Length));
        _writer.Write(frame);
        if ((frame.Length & 1) != 0)
        {
            _writer.Write((byte)0);
        }

        _index.Add(new FrameIndexEntry(relativeOffset, checked((uint)frame.Length)));
        _frameCount++;
        _frameBytes += frame.Length;
        if (frame.Length > _largestFrameBytes)
        {
            _largestFrameBytes = frame.Length;
        }
    }

    public void Finish()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_finished)
        {
            return;
        }

        var moviSize = checked((uint)(_stream.Position - _moviDataStart));
        _writer.Flush();
        PatchUInt32(_moviListSizePosition, moviSize);

        var endOfMovi = _stream.Position;
        _stream.Seek(endOfMovi, SeekOrigin.Begin);
        WriteFourCc("idx1");
        _writer.Write(checked((uint)(_index.Count * 16)));
        foreach (var entry in _index)
        {
            WriteFourCc("00dc");
            _writer.Write(AvifKeyFrameFlag);
            _writer.Write(entry.Offset);
            _writer.Write(entry.Size);
        }

        var fileLength = _stream.Position;
        if (fileLength - 8 > uint.MaxValue)
        {
            throw new IOException("The AVI recording exceeds the 4 GB RIFF container limit.");
        }

        var riffSize = checked((uint)(fileLength - 8));
        var microsecondsPerFrame = CalculateMicrosecondsPerFrame();
        var bytesPerSecond = CalculateAverageBytesPerSecond(fileLength);

        PatchUInt32(_riffSizePosition, riffSize);
        PatchUInt32(_avihMicrosecondsPerFramePosition, microsecondsPerFrame);
        PatchUInt32(_avihMaxBytesPerSecondPosition, bytesPerSecond);
        PatchUInt32(_avihTotalFramesPosition, checked((uint)_frameCount));
        PatchUInt32(_avihSuggestedBufferSizePosition, checked((uint)_largestFrameBytes));
        PatchUInt32(_strhLengthPosition, checked((uint)_frameCount));
        PatchUInt32(_strhSuggestedBufferSizePosition, checked((uint)_largestFrameBytes));

        _stream.Seek(fileLength, SeekOrigin.Begin);
        _stream.Flush();
        _finished = true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            if (!_finished)
            {
                Finish();
            }
        }
        finally
        {
            _disposed = true;
            _writer.Dispose();
        }
    }

    private void PatchUInt32(long position, uint value)
    {
        var end = _stream.Position;
        _stream.Seek(position, SeekOrigin.Begin);
        _writer.Write(value);
        _writer.Flush();
        _stream.Seek(end, SeekOrigin.Begin);
    }

    private uint CalculateMicrosecondsPerFrame()
    {
        var microseconds = 1_000_000d * _frameRateScale / _frameRateRate;
        if (!double.IsFinite(microseconds) || microseconds < 1d)
        {
            return 1;
        }

        if (microseconds > uint.MaxValue)
        {
            return uint.MaxValue;
        }

        return (uint)Math.Round(microseconds, MidpointRounding.AwayFromZero);
    }

    private uint CalculateAverageBytesPerSecond(long fileLength)
    {
        if (_frameCount == 0)
        {
            return 0;
        }

        var durationSeconds = (double)_frameCount * _frameRateScale / _frameRateRate;
        if (durationSeconds <= 0)
        {
            return 0;
        }

        var bytesPerSecond = fileLength / durationSeconds;
        if (!double.IsFinite(bytesPerSecond) || bytesPerSecond <= 0)
        {
            return 0;
        }

        return bytesPerSecond >= uint.MaxValue ? uint.MaxValue : (uint)Math.Round(bytesPerSecond);
    }

    private void WriteFourCc(string fourCc)
    {
        _writer.Write(Encoding.ASCII.GetBytes(fourCc));
    }

    private readonly record struct FrameIndexEntry(uint Offset, uint Size);
}
