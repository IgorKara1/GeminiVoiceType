using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GeminiVoiceType
{
    public class MicrophoneInfo
    {
        public int DeviceIndex { get; set; }
        public string Name { get; set; }

        public override string ToString()
        {
            return Name;
        }
    }

    public class AudioRecorder : IDisposable
    {
        private const int SampleRate = 16000;
        private const short BitsPerSample = 16;
        private const short Channels = 1;
        private const int BufferMilliseconds = 100;
        private const int BufferCount = 4;
        private const int MaxRecordingSeconds = 180; // 3 minutes safety cap

        private const int CALLBACK_EVENT = 0x00050000;
        private const int WHDR_DONE = 0x00000001;
        private const int WAVE_FORMAT_PCM = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WAVEINCAPS
        {
            public ushort wMid;
            public ushort wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname;
            public uint dwFormats;
            public ushort wChannels;
            public ushort wReserved1;
        }

        [DllImport("winmm.dll")]
        private static extern uint waveInGetNumDevs();

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern int waveInGetDevCaps(IntPtr uDeviceID, out WAVEINCAPS pwic, uint cbwic);

        [DllImport("winmm.dll")]
        private static extern int waveInOpen(
            out IntPtr phwi,
            int uDeviceID,
            ref WAVEFORMATEX lpFormat,
            IntPtr dwCallback,
            IntPtr dwInstance,
            int fdwOpen);

        [DllImport("winmm.dll")]
        private static extern int waveInPrepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        private static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        private static extern int waveInAddBuffer(IntPtr hwi, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        private static extern int waveInStart(IntPtr hwi);

        [DllImport("winmm.dll")]
        private static extern int waveInStop(IntPtr hwi);

        [DllImport("winmm.dll")]
        private static extern int waveInReset(IntPtr hwi);

        [DllImport("winmm.dll")]
        private static extern int waveInClose(IntPtr hwi);

        private IntPtr _hWaveIn = IntPtr.Zero;
        private AutoResetEvent _waveEvent;
        private ManualResetEvent _stopEvent;
        private Thread _captureThread;
        private MemoryStream _pcmStream;
        private readonly object _lock = new object();

        private byte[][] _buffers;
        private GCHandle[] _bufferHandles;
        private IntPtr[] _headerPtrs;

        private volatile bool _isRecording;
        private volatile bool _hasDetectedSpeech;
        private DateTime _recordStartTime;
        private DateTime _lastSpeechTime;

        private bool _autoStopOnSilence;
        private double _silenceTimeoutSeconds;
        private double _silenceThresholdRms;

        public event Action<float> LevelChanged;
        public event Action AutoStopRequested;

        public bool IsRecording
        {
            get { return _isRecording; }
        }

        public bool HasDetectedSpeech
        {
            get { return _hasDetectedSpeech; }
        }

        public TimeSpan Elapsed
        {
            get
            {
                if (!_isRecording) return TimeSpan.Zero;
                return DateTime.UtcNow - _recordStartTime;
            }
        }

        public static List<MicrophoneInfo> GetMicrophones()
        {
            List<MicrophoneInfo> list = new List<MicrophoneInfo>();
            list.Add(new MicrophoneInfo
            {
                DeviceIndex = -1,
                Name = "Системный микрофон (по умолчанию)"
            });

            uint count = waveInGetNumDevs();
            for (int i = 0; i < count; i++)
            {
                WAVEINCAPS caps;
                int res = waveInGetDevCaps(new IntPtr(i), out caps, (uint)Marshal.SizeOf(typeof(WAVEINCAPS)));
                if (res == 0)
                {
                    list.Add(new MicrophoneInfo
                    {
                        DeviceIndex = i,
                        Name = string.IsNullOrWhiteSpace(caps.szPname)
                            ? string.Format("Микрофон #{0}", i + 1)
                            : caps.szPname.Trim()
                    });
                }
            }

            return list;
        }

        public void Start(int deviceIndex, bool autoStopOnSilence, double silenceTimeoutSeconds, int silenceThresholdPercent)
        {
            lock (_lock)
            {
                if (_isRecording) return;

                _autoStopOnSilence = autoStopOnSilence;
                _silenceTimeoutSeconds = silenceTimeoutSeconds;
                // Map 1..50% to practical 16-bit normalized RMS threshold (0.004 .. 0.20)
                _silenceThresholdRms = Math.Max(0.004, silenceThresholdPercent * 0.004);
                _hasDetectedSpeech = false;
                _recordStartTime = DateTime.UtcNow;
                _lastSpeechTime = DateTime.UtcNow;

                _pcmStream = new MemoryStream();
                _waveEvent = new AutoResetEvent(false);
                _stopEvent = new ManualResetEvent(false);

                WAVEFORMATEX format = new WAVEFORMATEX();
                format.wFormatTag = WAVE_FORMAT_PCM;
                format.nChannels = (ushort)Channels;
                format.nSamplesPerSec = (uint)SampleRate;
                format.wBitsPerSample = (ushort)BitsPerSample;
                format.nBlockAlign = (ushort)(Channels * (BitsPerSample / 8));
                format.nAvgBytesPerSec = (uint)(SampleRate * format.nBlockAlign);
                format.cbSize = 0;

                int openResult = waveInOpen(
                    out _hWaveIn,
                    deviceIndex,
                    ref format,
                    _waveEvent.SafeWaitHandle.DangerousGetHandle(),
                    IntPtr.Zero,
                    CALLBACK_EVENT);

                if (openResult != 0 && deviceIndex != -1)
                {
                    // Fallback to system default device if saved index disappeared
                    openResult = waveInOpen(
                        out _hWaveIn,
                        -1,
                        ref format,
                        _waveEvent.SafeWaitHandle.DangerousGetHandle(),
                        IntPtr.Zero,
                        CALLBACK_EVENT);
                }

                if (openResult != 0)
                {
                    CleanupResources();
                    throw new InvalidOperationException(
                        string.Format("Не удалось открыть микрофон (код ошибки WinMM: {0}). Проверьте подключение и разрешения микрофона в Windows.", openResult));
                }

                int bytesPerBuffer = (SampleRate * (BitsPerSample / 8) * Channels * BufferMilliseconds) / 1000;
                uint headerSize = (uint)Marshal.SizeOf(typeof(WAVEHDR));

                _buffers = new byte[BufferCount][];
                _bufferHandles = new GCHandle[BufferCount];
                _headerPtrs = new IntPtr[BufferCount];

                for (int i = 0; i < BufferCount; i++)
                {
                    _buffers[i] = new byte[bytesPerBuffer];
                    _bufferHandles[i] = GCHandle.Alloc(_buffers[i], GCHandleType.Pinned);

                    WAVEHDR hdr = new WAVEHDR();
                    hdr.lpData = _bufferHandles[i].AddrOfPinnedObject();
                    hdr.dwBufferLength = (uint)bytesPerBuffer;
                    hdr.dwFlags = 0;

                    _headerPtrs[i] = Marshal.AllocHGlobal((int)headerSize);
                    Marshal.StructureToPtr(hdr, _headerPtrs[i], false);

                    int prepRes = waveInPrepareHeader(_hWaveIn, _headerPtrs[i], headerSize);
                    if (prepRes != 0)
                    {
                        CleanupResources();
                        throw new InvalidOperationException("Ошибка подготовки аудио-буфера (waveInPrepareHeader).");
                    }

                    int addRes = waveInAddBuffer(_hWaveIn, _headerPtrs[i], headerSize);
                    if (addRes != 0)
                    {
                        CleanupResources();
                        throw new InvalidOperationException("Ошибка добавления аудио-буфера (waveInAddBuffer).");
                    }
                }

                int startRes = waveInStart(_hWaveIn);
                if (startRes != 0)
                {
                    CleanupResources();
                    throw new InvalidOperationException("Не удалось начать запись с микрофона (waveInStart).");
                }

                _isRecording = true;
                _captureThread = new Thread(CaptureLoop);
                _captureThread.IsBackground = true;
                _captureThread.Name = "GeminiVoiceType.AudioCapture";
                _captureThread.Start();
            }
        }

        private void CaptureLoop()
        {
            uint headerSize = (uint)Marshal.SizeOf(typeof(WAVEHDR));
            WaitHandle[] handles = new WaitHandle[] { _stopEvent, _waveEvent };
            bool autoStopTriggered = false;

            while (_isRecording)
            {
                int signaled = WaitHandle.WaitAny(handles, 200);
                if (signaled == 0 || !_isRecording)
                {
                    break;
                }

                for (int i = 0; i < BufferCount; i++)
                {
                    if (_headerPtrs[i] == IntPtr.Zero) continue;

                    WAVEHDR hdr = (WAVEHDR)Marshal.PtrToStructure(_headerPtrs[i], typeof(WAVEHDR));
                    if ((hdr.dwFlags & WHDR_DONE) != 0)
                    {
                        int recorded = (int)hdr.dwBytesRecorded;
                        if (recorded > 0)
                        {
                            _pcmStream.Write(_buffers[i], 0, recorded);
                            double rms = ComputeRms(_buffers[i], recorded);

                            Action<float> levelHandler = LevelChanged;
                            if (levelHandler != null)
                            {
                                // Scale RMS for nice visual bar response
                                float visual = (float)Math.Min(1.0, rms * 5.0);
                                levelHandler(visual);
                            }

                            if (rms >= _silenceThresholdRms)
                            {
                                _hasDetectedSpeech = true;
                                _lastSpeechTime = DateTime.UtcNow;
                            }
                        }

                        if (_isRecording)
                        {
                            hdr.dwBytesRecorded = 0;
                            hdr.dwFlags &= ~(uint)WHDR_DONE;
                            Marshal.StructureToPtr(hdr, _headerPtrs[i], false);
                            waveInAddBuffer(_hWaveIn, _headerPtrs[i], headerSize);
                        }
                    }
                }

                DateTime now = DateTime.UtcNow;
                double totalSeconds = (now - _recordStartTime).TotalSeconds;

                if (totalSeconds >= MaxRecordingSeconds && !autoStopTriggered)
                {
                    autoStopTriggered = true;
                    TriggerAutoStop();
                    break;
                }

                if (_autoStopOnSilence && !autoStopTriggered)
                {
                    if (_hasDetectedSpeech && (now - _lastSpeechTime).TotalSeconds >= _silenceTimeoutSeconds)
                    {
                        autoStopTriggered = true;
                        TriggerAutoStop();
                        break;
                    }
                    // If user pressed hotkey and stayed completely silent for 12 seconds, auto-stop
                    if (!_hasDetectedSpeech && totalSeconds >= 12.0)
                    {
                        autoStopTriggered = true;
                        TriggerAutoStop();
                        break;
                    }
                }
            }
        }

        private void TriggerAutoStop()
        {
            Action handler = AutoStopRequested;
            if (handler != null)
            {
                ThreadPool.QueueUserWorkItem(delegate { handler(); });
            }
        }

        private static double ComputeRms(byte[] buffer, int bytesRecorded)
        {
            int sampleCount = bytesRecorded / 2;
            if (sampleCount == 0) return 0.0;

            double sumSquares = 0.0;
            for (int i = 0; i < bytesRecorded - 1; i += 2)
            {
                short sample = (short)(buffer[i] | (buffer[i + 1] << 8));
                double normalized = sample / 32768.0;
                sumSquares += normalized * normalized;
            }

            return Math.Sqrt(sumSquares / sampleCount);
        }

        public byte[] StopAndGetWav()
        {
            lock (_lock)
            {
                if (!_isRecording && _hWaveIn == IntPtr.Zero)
                {
                    return null;
                }

                _isRecording = false;
                if (_stopEvent != null)
                {
                    _stopEvent.Set();
                }

                if (_hWaveIn != IntPtr.Zero)
                {
                    waveInStop(_hWaveIn);
                    waveInReset(_hWaveIn);
                }

                if (_captureThread != null && _captureThread.IsAlive)
                {
                    _captureThread.Join(1000);
                }

                // Drain any final recorded bytes from headers after waveInReset
                if (_headerPtrs != null && _pcmStream != null)
                {
                    for (int i = 0; i < _headerPtrs.Length; i++)
                    {
                        if (_headerPtrs[i] == IntPtr.Zero) continue;
                        WAVEHDR hdr = (WAVEHDR)Marshal.PtrToStructure(_headerPtrs[i], typeof(WAVEHDR));
                        if ((hdr.dwFlags & WHDR_DONE) != 0 && hdr.dwBytesRecorded > 0)
                        {
                            int recorded = (int)Math.Min(hdr.dwBytesRecorded, (uint)_buffers[i].Length);
                            _pcmStream.Write(_buffers[i], 0, recorded);
                        }
                    }
                }

                byte[] pcmBytes = _pcmStream != null ? _pcmStream.ToArray() : new byte[0];
                CleanupResources();

                if (pcmBytes.Length < 1600) // Less than 50ms of audio
                {
                    return null;
                }

                return BuildWavBytes(pcmBytes);
            }
        }

        public void Cancel()
        {
            StopAndGetWav();
        }

        private static byte[] BuildWavBytes(byte[] pcmData)
        {
            using (MemoryStream ms = new MemoryStream(44 + pcmData.Length))
            using (BinaryWriter writer = new BinaryWriter(ms, Encoding.ASCII))
            {
                int byteRate = SampleRate * Channels * (BitsPerSample / 8);
                short blockAlign = (short)(Channels * (BitsPerSample / 8));

                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + pcmData.Length);
                writer.Write(Encoding.ASCII.GetBytes("WAVE"));

                writer.Write(Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16); // Subchunk1Size for PCM
                writer.Write((short)WAVE_FORMAT_PCM);
                writer.Write(Channels);
                writer.Write(SampleRate);
                writer.Write(byteRate);
                writer.Write(blockAlign);
                writer.Write(BitsPerSample);

                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(pcmData.Length);
                writer.Write(pcmData);

                return ms.ToArray();
            }
        }

        private void CleanupResources()
        {
            uint headerSize = (uint)Marshal.SizeOf(typeof(WAVEHDR));

            if (_hWaveIn != IntPtr.Zero && _headerPtrs != null)
            {
                for (int i = 0; i < _headerPtrs.Length; i++)
                {
                    if (_headerPtrs[i] != IntPtr.Zero)
                    {
                        waveInUnprepareHeader(_hWaveIn, _headerPtrs[i], headerSize);
                        Marshal.FreeHGlobal(_headerPtrs[i]);
                        _headerPtrs[i] = IntPtr.Zero;
                    }
                }
            }

            if (_bufferHandles != null)
            {
                for (int i = 0; i < _bufferHandles.Length; i++)
                {
                    if (_bufferHandles[i].IsAllocated)
                    {
                        _bufferHandles[i].Free();
                    }
                }
            }

            if (_hWaveIn != IntPtr.Zero)
            {
                waveInClose(_hWaveIn);
                _hWaveIn = IntPtr.Zero;
            }

            if (_waveEvent != null)
            {
                _waveEvent.Dispose();
                _waveEvent = null;
            }

            if (_stopEvent != null)
            {
                _stopEvent.Dispose();
                _stopEvent = null;
            }

            if (_pcmStream != null)
            {
                _pcmStream.Dispose();
                _pcmStream = null;
            }

            _buffers = null;
            _bufferHandles = null;
            _headerPtrs = null;
            _captureThread = null;
        }

        public void Dispose()
        {
            Cancel();
        }
    }
}
