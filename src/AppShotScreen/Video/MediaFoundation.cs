using System.Runtime.InteropServices;

namespace AppShotScreen.Video;

/// <summary>
/// Lo mínimo de Media Foundation para escribir un MP4 (H.264 + AAC) con el "sink writer" de Windows.
/// Usa el codificador del sistema (por hardware si la tarjeta gráfica lo tiene): no hace falta ffmpeg.
/// Las llamadas COM van por la tabla de métodos (vtable) para no declarar interfaces enormes.
/// </summary>
internal static unsafe class MF
{
    public static readonly Guid MediaTypeVideo = new("73646976-0000-0010-8000-00AA00389B71");
    public static readonly Guid MediaTypeAudio = new("73647561-0000-0010-8000-00AA00389B71");
    public static readonly Guid VideoFormatH264 = new("34363248-0000-0010-8000-00AA00389B71");
    public static readonly Guid VideoFormatRGB32 = new("00000016-0000-0010-8000-00AA00389B71");
    public static readonly Guid AudioFormatAAC = new("00001610-0000-0010-8000-00AA00389B71");
    public static readonly Guid AudioFormatPCM = new("00000001-0000-0010-8000-00AA00389B71");

    public static readonly Guid MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    public static readonly Guid MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    public static readonly Guid MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    public static readonly Guid MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    public static readonly Guid MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    public static readonly Guid MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    public static readonly Guid MT_MPEG2_PROFILE = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    public static readonly Guid MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    public static readonly Guid MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    public static readonly Guid MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    public static readonly Guid MT_AUDIO_AVG_BYTES_PER_SECOND = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    public static readonly Guid MT_AUDIO_BLOCK_ALIGNMENT = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    public static readonly Guid MT_ALL_SAMPLES_INDEPENDENT = new("c9173739-5e56-461c-b713-46fb995cb95f");
    public static readonly Guid READWRITE_ENABLE_HARDWARE_TRANSFORMS = new("a634a91c-822b-41b9-a494-4de4643612b0");

    private const uint MF_VERSION = 0x00020070;

    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFShutdown();
    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFCreateAttributes(out IntPtr attributes, uint initialSize);
    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFCreateMediaType(out IntPtr mediaType);
    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFCreateSample(out IntPtr sample);
    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFCreateMemoryBuffer(uint maxLength, out IntPtr buffer);
    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IntPtr sinkWriter);

    private static void Check(int hr, string what)
    {
        if (hr < 0) throw new COMException($"Media Foundation: {what} (0x{hr:X8})", hr);
    }

    public static void Startup() => Check(MFStartup(MF_VERSION, 0), "MFStartup");
    public static void Shutdown() => MFShutdown();

    private static void** Vtbl(IntPtr obj) => *(void***)obj;

    // IMFAttributes: 3 métodos de IUnknown + SetUINT32 (18), SetUINT64 (19), SetGUID (21).
    public static void SetUInt32(IntPtr attrs, Guid key, uint value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)Vtbl(attrs)[3 + 18])(attrs, &key, value), "SetUINT32");
    public static void SetUInt64(IntPtr attrs, Guid key, ulong value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)Vtbl(attrs)[3 + 19])(attrs, &key, value), "SetUINT64");
    public static void SetGuid(IntPtr attrs, Guid key, Guid value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Vtbl(attrs)[3 + 21])(attrs, &key, &value), "SetGUID");
    public static void SetPair(IntPtr attrs, Guid key, uint hi, uint lo) => SetUInt64(attrs, key, ((ulong)hi << 32) | lo);

    public static IntPtr CreateAttributes()
    {
        Check(MFCreateAttributes(out var a, 4), "MFCreateAttributes");
        return a;
    }

    public static IntPtr CreateMediaType()
    {
        Check(MFCreateMediaType(out var t), "MFCreateMediaType");
        return t;
    }

    public static IntPtr CreateSinkWriter(string path, IntPtr attributes)
    {
        Check(MFCreateSinkWriterFromURL(path, IntPtr.Zero, attributes, out var w), "MFCreateSinkWriterFromURL");
        return w;
    }

    // IMFSinkWriter: AddStream (3), SetInputMediaType (4), BeginWriting (5), WriteSample (6), Finalize (11).
    public static uint AddStream(IntPtr writer, IntPtr mediaType)
    {
        uint index;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)Vtbl(writer)[3])(writer, mediaType, &index), "AddStream");
        return index;
    }

    public static void SetInputMediaType(IntPtr writer, uint stream, IntPtr mediaType) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Vtbl(writer)[4])(writer, stream, mediaType, IntPtr.Zero), "SetInputMediaType");

    public static void BeginWriting(IntPtr writer) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Vtbl(writer)[5])(writer), "BeginWriting");

    public static void WriteSample(IntPtr writer, uint stream, IntPtr sample) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int>)Vtbl(writer)[6])(writer, stream, sample), "WriteSample");

    public static void FinalizeWriter(IntPtr writer) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Vtbl(writer)[11])(writer), "Finalize");

    /// <summary>Crea una muestra con una copia de los bytes, su instante y su duración (unidades de 100 ns).</summary>
    public static IntPtr CreateSample(ReadOnlySpan<byte> data, long time, long duration)
    {
        Check(MFCreateMemoryBuffer((uint)data.Length, out var buffer), "MFCreateMemoryBuffer");
        try
        {
            // IMFMediaBuffer: Lock (3), Unlock (4), SetCurrentLength (6).
            byte* dst;
            uint max, cur;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)Vtbl(buffer)[3])(buffer, &dst, &max, &cur), "Lock");
            data.CopyTo(new Span<byte>(dst, data.Length));
            ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vtbl(buffer)[4])(buffer);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Vtbl(buffer)[6])(buffer, (uint)data.Length), "SetCurrentLength");

            Check(MFCreateSample(out var sample), "MFCreateSample");
            // IMFSample = IMFAttributes (30 métodos) + SetSampleTime (3+30+3), SetSampleDuration (3+30+5), AddBuffer (3+30+9).
            var v = Vtbl(sample);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)v[36])(sample, time), "SetSampleTime");
            Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)v[38])(sample, duration), "SetSampleDuration");
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)v[42])(sample, buffer), "AddBuffer");
            return sample;
        }
        finally
        {
            Marshal.Release(buffer); // la muestra guarda su propia referencia
        }
    }

    public static void Release(IntPtr p)
    {
        if (p != IntPtr.Zero) Marshal.Release(p);
    }
}

/// <summary>Escribe un MP4: un flujo de video (imágenes BGRA) y, si se pide, uno de audio (PCM 16 bits estéreo).</summary>
internal sealed class Mp4Writer : IDisposable
{
    public const int AudioRate = 48000;
    public const int AudioChannels = 2;

    private readonly object _lock = new();
    private IntPtr _writer;
    private readonly uint _videoStream;
    private readonly uint _audioStream = uint.MaxValue;
    private readonly int _width, _height;
    private bool _finished;

    public bool HasAudio => _audioStream != uint.MaxValue;

    public Mp4Writer(string path, int width, int height, int fps, bool withAudio)
    {
        _width = width;
        _height = height;
        MF.Startup();
        IntPtr attrs = MF.CreateAttributes();
        IntPtr outV = IntPtr.Zero, inV = IntPtr.Zero, outA = IntPtr.Zero, inA = IntPtr.Zero;
        try
        {
            // SNAPNOVA_SOFTWARE_ENCODER=1 fuerza el codificador por software (para probar equipos sin codificador en la tarjeta).
            bool software = Environment.GetEnvironmentVariable("SNAPNOVA_SOFTWARE_ENCODER") == "1";
            MF.SetUInt32(attrs, MF.READWRITE_ENABLE_HARDWARE_TRANSFORMS, software ? 0u : 1u);
            _writer = MF.CreateSinkWriter(path, attrs);

            // Pantallas: mucho detalle fino (texto). ~0,12 bits por píxel y fotograma, entre 3 y 40 Mbps.
            uint bitrate = (uint)Math.Clamp(width * (long)height * fps * 0.12, 3_000_000, 40_000_000);
            outV = MF.CreateMediaType();
            MF.SetGuid(outV, MF.MT_MAJOR_TYPE, MF.MediaTypeVideo);
            MF.SetGuid(outV, MF.MT_SUBTYPE, MF.VideoFormatH264);
            MF.SetUInt32(outV, MF.MT_AVG_BITRATE, bitrate);
            MF.SetUInt32(outV, MF.MT_INTERLACE_MODE, 2); // progresivo
            MF.SetUInt32(outV, MF.MT_MPEG2_PROFILE, 100); // H.264 High
            MF.SetPair(outV, MF.MT_FRAME_SIZE, (uint)width, (uint)height);
            MF.SetPair(outV, MF.MT_FRAME_RATE, (uint)fps, 1);
            MF.SetPair(outV, MF.MT_PIXEL_ASPECT_RATIO, 1, 1);
            _videoStream = MF.AddStream(_writer, outV);

            inV = MF.CreateMediaType();
            MF.SetGuid(inV, MF.MT_MAJOR_TYPE, MF.MediaTypeVideo);
            MF.SetGuid(inV, MF.MT_SUBTYPE, MF.VideoFormatRGB32);
            MF.SetUInt32(inV, MF.MT_INTERLACE_MODE, 2);
            MF.SetPair(inV, MF.MT_FRAME_SIZE, (uint)width, (uint)height);
            MF.SetPair(inV, MF.MT_FRAME_RATE, (uint)fps, 1);
            MF.SetPair(inV, MF.MT_PIXEL_ASPECT_RATIO, 1, 1);
            MF.SetUInt32(inV, MF.MT_DEFAULT_STRIDE, (uint)(width * 4)); // positivo = de arriba abajo
            MF.SetUInt32(inV, MF.MT_ALL_SAMPLES_INDEPENDENT, 1);
            MF.SetInputMediaType(_writer, _videoStream, inV);

            if (withAudio)
            {
                outA = MF.CreateMediaType();
                MF.SetGuid(outA, MF.MT_MAJOR_TYPE, MF.MediaTypeAudio);
                MF.SetGuid(outA, MF.MT_SUBTYPE, MF.AudioFormatAAC);
                MF.SetUInt32(outA, MF.MT_AUDIO_BITS_PER_SAMPLE, 16);
                MF.SetUInt32(outA, MF.MT_AUDIO_SAMPLES_PER_SECOND, AudioRate);
                MF.SetUInt32(outA, MF.MT_AUDIO_NUM_CHANNELS, AudioChannels);
                MF.SetUInt32(outA, MF.MT_AUDIO_AVG_BYTES_PER_SECOND, 24000); // 192 kbps
                _audioStream = MF.AddStream(_writer, outA);

                inA = MF.CreateMediaType();
                MF.SetGuid(inA, MF.MT_MAJOR_TYPE, MF.MediaTypeAudio);
                MF.SetGuid(inA, MF.MT_SUBTYPE, MF.AudioFormatPCM);
                MF.SetUInt32(inA, MF.MT_AUDIO_BITS_PER_SAMPLE, 16);
                MF.SetUInt32(inA, MF.MT_AUDIO_SAMPLES_PER_SECOND, AudioRate);
                MF.SetUInt32(inA, MF.MT_AUDIO_NUM_CHANNELS, AudioChannels);
                MF.SetUInt32(inA, MF.MT_AUDIO_BLOCK_ALIGNMENT, AudioChannels * 2);
                MF.SetUInt32(inA, MF.MT_AUDIO_AVG_BYTES_PER_SECOND, AudioRate * AudioChannels * 2);
                MF.SetInputMediaType(_writer, _audioStream, inA);
            }
            MF.BeginWriting(_writer);
        }
        catch
        {
            MF.Release(_writer);
            _writer = IntPtr.Zero;
            MF.Shutdown();
            throw;
        }
        finally
        {
            MF.Release(attrs);
            MF.Release(outV);
            MF.Release(inV);
            MF.Release(outA);
            MF.Release(inA);
        }
    }

    /// <summary>Fotograma BGRA de arriba abajo (ancho × alto × 4 bytes). Tiempos en unidades de 100 ns.</summary>
    public void WriteVideo(ReadOnlySpan<byte> bgra, long time, long duration)
    {
        if (bgra.Length < _width * _height * 4) throw new ArgumentException("fotograma incompleto");
        Write(_videoStream, bgra[..(_width * _height * 4)], time, duration);
    }

    /// <summary>Audio PCM de 16 bits, 48 kHz, estéreo intercalado.</summary>
    public void WriteAudio(ReadOnlySpan<byte> pcm, long time)
    {
        if (!HasAudio || pcm.Length == 0) return;
        long duration = pcm.Length / (AudioChannels * 2) * 10_000_000L / AudioRate;
        Write(_audioStream, pcm, time, duration);
    }

    private void Write(uint stream, ReadOnlySpan<byte> data, long time, long duration)
    {
        lock (_lock)
        {
            if (_finished || _writer == IntPtr.Zero) return;
            IntPtr sample = MF.CreateSample(data, time, duration);
            try { MF.WriteSample(_writer, stream, sample); }
            finally { MF.Release(sample); }
        }
    }

    /// <summary>Cierra el archivo (escribe el índice del MP4). Sin esto el video no se puede abrir.</summary>
    public void Finish()
    {
        lock (_lock)
        {
            if (_finished || _writer == IntPtr.Zero) return;
            _finished = true;
            MF.FinalizeWriter(_writer);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _finished = true;
            if (_writer == IntPtr.Zero) return;
            MF.Release(_writer);
            _writer = IntPtr.Zero;
        }
        MF.Shutdown();
    }
}
