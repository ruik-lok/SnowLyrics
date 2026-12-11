using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace SnowLyricsApp
{
    internal static class WasapiSpectrumEngine
    {
        public const int BandCount = 24;
        private const int FftSize = 512;

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            int GetState(out int pdwState);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
            int GetBufferSize(out uint pNumBufferFrames);
            int GetStreamLatency(out long phnsLatency);
            int GetCurrentPadding(out uint pNumPaddingFrames);
            int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
            int GetMixFormat(out IntPtr ppDeviceFormat);
            int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
            int Start();
            int Stop();
            int Reset();
            int SetEventHandle(IntPtr eventHandle);
            int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioCaptureClient
        {
            int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
            int ReleaseBuffer(uint numFramesRead);
            int GetNextPacketSize(out uint pNumFramesInNextPacket);
        }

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

        private const int CLSCTX_ALL = 23;
        private const int AUDCLNT_SHAREMODE_SHARED = 0;
        private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
        private const ushort WAVE_FORMAT_IEEE_FLOAT = 0x0003;
        private const ushort WAVE_FORMAT_EXTENSIBLE = 0xFFFE;

        private static readonly object _ctrlLock = new object();
        private static readonly object _dataLock = new object();
        private static readonly double[] _bands = new double[BandCount];
        private static DateTime _lastActiveReqUtc = DateTime.MinValue;
        private static DateTime _lastDataUtc = DateTime.MinValue;
        private static bool _wantActive = false;
        private static bool _running = false;
        private static bool _supported = true;
        private static Thread _worker;

        private static readonly double[] _hann = BuildHannWindow();
        private static readonly float[] _sampleRing = new float[FftSize];
        private static int _ringIdx = 0;
        private static readonly double[] _re = new double[FftSize];
        private static readonly double[] _im = new double[FftSize];
        private static double _runningPeakRef = 0.08;

        private static double[] BuildHannWindow()
        {
            var w = new double[FftSize];
            for (int i = 0; i < FftSize; i++)
                w[i] = 0.5 * (1.0 - Math.Cos((2.0 * Math.PI * i) / (FftSize - 1)));
            return w;
        }

        public static void SetActive(bool active)
        {
            if (!_supported) return;
            lock (_ctrlLock)
            {
                if (active)
                {
                    _lastActiveReqUtc = DateTime.UtcNow;
                    _wantActive = true;
                    if (!_running)
                    {
                        _running = true;
                        _worker = new Thread(CaptureLoop)
                        {
                            IsBackground = true,
                            Name = "SnowLyricsWasapiFft"
                        };
                        try { _worker.SetApartmentState(ApartmentState.MTA); } catch { }
                        _worker.Start();
                    }
                }
                else
                {
                    _wantActive = false;
                }
            }
        }

        public static bool TryGetBands(double[] dest24)
        {
            if (dest24 == null || dest24.Length < BandCount || !_supported) return false;
            lock (_dataLock)
            {
                if ((DateTime.UtcNow - _lastDataUtc).TotalMilliseconds > 650.0)
                    return false;
                Array.Copy(_bands, dest24, BandCount);
                return true;
            }
        }

        public static void Shutdown()
        {
            lock (_ctrlLock)
            {
                _wantActive = false;
                _lastActiveReqUtc = DateTime.MinValue;
            }
            Thread t = _worker;
            if (t != null && t.IsAlive)
            {
                try { t.Join(350); } catch { }
            }
        }

        private static void ReleaseCom(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try { Marshal.ReleaseComObject(obj); } catch { }
            }
        }

        private static void CaptureLoop()
        {
            IMMDeviceEnumerator devEnum = null;
            IMMDevice device = null;
            IAudioClient client = null;
            IAudioCaptureClient capture = null;
            IntPtr mixFormatPtr = IntPtr.Zero;
            int channels = 2;
            int sampleRate = 48000;
            int bitsPerSample = 32;
            bool isFloat = true;
            byte[] readBuf = new byte[65536];

            try
            {
                devEnum = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                if (devEnum.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null)
                {
                    _supported = false;
                    return;
                }

                Guid iidClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
                object clientObj;
                if (device.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out clientObj) != 0 || clientObj == null)
                {
                    _supported = false;
                    return;
                }
                client = (IAudioClient)clientObj;

                if (client.GetMixFormat(out mixFormatPtr) != 0 || mixFormatPtr == IntPtr.Zero)
                {
                    _supported = false;
                    return;
                }

                var wfx = (WAVEFORMATEX)Marshal.PtrToStructure(mixFormatPtr, typeof(WAVEFORMATEX));
                channels = Math.Max(1, (int)wfx.nChannels);
                sampleRate = Math.Max(8000, (int)wfx.nSamplesPerSec);
                bitsPerSample = Math.Max(16, (int)wfx.wBitsPerSample);
                if (wfx.wFormatTag == WAVE_FORMAT_IEEE_FLOAT)
                {
                    isFloat = true;
                }
                else if (wfx.wFormatTag == WAVE_FORMAT_EXTENSIBLE && wfx.cbSize >= 22)
                {
                    int subFormatTag = Marshal.ReadInt32(mixFormatPtr, Marshal.SizeOf(typeof(WAVEFORMATEX)) + 6);
                    isFloat = (subFormatTag == 3);
                }
                else
                {
                    isFloat = false;
                }

                long bufferDuration = 1000000;
                int hrInit = client.Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_LOOPBACK, bufferDuration, 0, mixFormatPtr, IntPtr.Zero);
                if (hrInit != 0)
                {
                    _supported = false;
                    return;
                }

                Guid iidCap = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
                object capObj;
                if (client.GetService(ref iidCap, out capObj) != 0 || capObj == null)
                {
                    _supported = false;
                    return;
                }
                capture = (IAudioCaptureClient)capObj;
                client.Start();

                int frameAdvance = Math.Max(1, sampleRate / 48000);
                int subSkip = 0;

                while (true)
                {
                    bool keepGoing;
                    lock (_ctrlLock)
                    {
                        keepGoing = _wantActive || (DateTime.UtcNow - _lastActiveReqUtc).TotalMilliseconds < 1500.0;
                    }
                    if (!keepGoing) break;

                    uint packetFrames = 0;
                    if (capture.GetNextPacketSize(out packetFrames) != 0) break;

                    if (packetFrames == 0)
                    {
                        Thread.Sleep(14);
                        continue;
                    }

                    bool gotNewSamples = false;
                    while (packetFrames > 0)
                    {
                        IntPtr dataPtr;
                        uint framesRead;
                        uint flags;
                        ulong devPos, qpcPos;
                        int hrBuf = capture.GetBuffer(out dataPtr, out framesRead, out flags, out devPos, out qpcPos);
                        if (hrBuf != 0) break;

                        try
                        {
                            bool silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || dataPtr == IntPtr.Zero;
                            int bytesPerSample = bitsPerSample / 8;
                            int blockBytes = channels * bytesPerSample;
                            int totalBytes = checked((int)framesRead * blockBytes);

                            if (!silent && totalBytes > 0)
                            {
                                if (readBuf.Length < totalBytes)
                                    readBuf = new byte[Math.Max(totalBytes, readBuf.Length * 2)];
                                Marshal.Copy(dataPtr, readBuf, 0, totalBytes);
                            }

                            for (int f = 0; f < (int)framesRead; f++)
                            {
                                subSkip++;
                                if (subSkip < frameAdvance) continue;
                                subSkip = 0;

                                float mono = 0f;
                                if (!silent)
                                {
                                    int baseOff = f * blockBytes;
                                    if (isFloat && bitsPerSample == 32)
                                    {
                                        float sum = 0f;
                                        for (int c = 0; c < channels; c++)
                                            sum += BitConverter.ToSingle(readBuf, baseOff + c * 4);
                                        mono = sum / channels;
                                    }
                                    else if (!isFloat && bitsPerSample == 16)
                                    {
                                        float sum = 0f;
                                        for (int c = 0; c < channels; c++)
                                            sum += BitConverter.ToInt16(readBuf, baseOff + c * 2) / 32768f;
                                        mono = sum / channels;
                                    }
                                }
                                _sampleRing[_ringIdx] = mono;
                                _ringIdx = (_ringIdx + 1) & (FftSize - 1);
                                gotNewSamples = true;
                            }
                        }
                        finally
                        {
                            capture.ReleaseBuffer(framesRead);
                        }

                        if (capture.GetNextPacketSize(out packetFrames) != 0) break;
                    }

                    if (gotNewSamples)
                        ComputeFftAndSmooth(sampleRate / Math.Max(1, frameAdvance));
                }
            }
            catch
            {
                _supported = false;
            }
            finally
            {
                try { if (client != null) client.Stop(); } catch { }
                if (mixFormatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(mixFormatPtr);
                ReleaseCom(capture);
                ReleaseCom(client);
                ReleaseCom(device);
                ReleaseCom(devEnum);
                lock (_ctrlLock)
                {
                    _running = false;
                }
            }
        }

        private static void ComputeFftAndSmooth(int effRate)
        {
            for (int i = 0; i < FftSize; i++)
            {
                int idx = (_ringIdx + i) & (FftSize - 1);
                _re[i] = _sampleRing[idx] * _hann[i];
                _im[i] = 0.0;
            }

            int j = 0;
            for (int i = 0; i < FftSize; i++)
            {
                if (i < j)
                {
                    double tr = _re[i]; _re[i] = _re[j]; _re[j] = tr;
                    double ti = _im[i]; _im[i] = _im[j]; _im[j] = ti;
                }
                int m = FftSize >> 1;
                while (m >= 1 && j >= m)
                {
                    j -= m;
                    m >>= 1;
                }
                j += m;
            }

            for (int len = 2; len <= FftSize; len <<= 1)
            {
                double ang = -2.0 * Math.PI / len;
                double wLenRe = Math.Cos(ang);
                double wLenIm = Math.Sin(ang);
                int half = len >> 1;
                for (int i = 0; i < FftSize; i += len)
                {
                    double wRe = 1.0;
                    double wIm = 0.0;
                    for (int k = 0; k < half; k++)
                    {
                        double uRe = _re[i + k];
                        double uIm = _im[i + k];
                        double vRe = _re[i + k + half] * wRe - _im[i + k + half] * wIm;
                        double vIm = _re[i + k + half] * wIm + _im[i + k + half] * wRe;
                        _re[i + k] = uRe + vRe;
                        _im[i + k] = uIm + vIm;
                        _re[i + k + half] = uRe - vRe;
                        _im[i + k + half] = uIm - vIm;
                        double nextRe = wRe * wLenRe - wIm * wLenIm;
                        wIm = wRe * wLenIm + wIm * wLenRe;
                        wRe = nextRe;
                    }
                }
            }

            double binHz = (double)effRate / FftSize;
            const double minHz = 60.0;
            const double maxHz = 14000.0;
            double ratio = Math.Pow(maxHz / minHz, 1.0 / BandCount);

            var rawBands = new double[BandCount];
            double frameMax = 0.001;
            for (int b = 0; b < BandCount; b++)
            {
                double fLow = minHz * Math.Pow(ratio, b);
                double fHigh = minHz * Math.Pow(ratio, b + 1);
                int k0 = Math.Max(1, (int)Math.Floor(fLow / binHz));
                int k1 = Math.Min((FftSize / 2) - 1, Math.Max(k0, (int)Math.Ceiling(fHigh / binHz)));
                double sumMag = 0.0;
                int cnt = 0;
                for (int k = k0; k <= k1; k++)
                {
                    double mag = Math.Sqrt(_re[k] * _re[k] + _im[k] * _im[k]) / (FftSize * 0.25);
                    sumMag += mag;
                    cnt++;
                }
                double avg = cnt > 0 ? (sumMag / cnt) : 0.0;
                double tilt = 1.0 + (b / (double)BandCount) * 1.15;
                double val = Math.Log(1.0 + avg * tilt * 14.0);
                rawBands[b] = val;
                if (val > frameMax) frameMax = val;
            }

            _runningPeakRef = frameMax > _runningPeakRef
                ? (_runningPeakRef * 0.65 + frameMax * 0.35)
                : Math.Max(0.06, _runningPeakRef * 0.992);

            lock (_dataLock)
            {
                for (int b = 0; b < BandCount; b++)
                {
                    double norm = Math.Max(0.04, Math.Min(1.0, rawBands[b] / Math.Max(0.08, _runningPeakRef * 1.08)));
                    double cur = _bands[b];
                    _bands[b] = norm > cur ? (cur + (norm - cur) * 0.55) : (cur + (norm - cur) * 0.20);
                }
                _lastDataUtc = DateTime.UtcNow;
            }
        }
    }
}
