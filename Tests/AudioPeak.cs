using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace MarsV
{
    // Standalone integration probe. Reads a scalar from the default multimedia render
    // endpoint selected at startup. No audio stream, source list or volume controls.
    internal static class AudioPeak
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
            InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow,int mask,out IntPtr collection);
            void GetDefaultAudioEndpoint(int flow,int role,out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
            InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            void Activate(ref Guid id,int context,IntPtr parameters,
                [MarshalAs(UnmanagedType.Interface)] out IAudioMeterInformation meter);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"),
            InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeterInformation
        {
            void GetPeakValue(out float peak);
        }

        [MTAThread]
        private static int Main()
        {
            const int Render=0, Multimedia=1, AllContexts=23;
            const int Limit=150000, Interval=100;
            var clock=Stopwatch.StartNew();
            var done=new ManualResetEvent(false);
            var reader=new Thread(()=>
            {
                try
                {
                    using (var input=Console.OpenStandardInput())
                        while (input.ReadByte()!=-1) { }
                }
                catch (IOException) { }
                finally { done.Set(); }
            }) { IsBackground=true };
            reader.Start();

            IMMDeviceEnumerator devices=null;
            IMMDevice output=null;
            IAudioMeterInformation meter=null;
            try
            {
                devices=(IMMDeviceEnumerator)new MMDeviceEnumerator();
                devices.GetDefaultAudioEndpoint(Render,Multimedia,out output);
                var id=typeof(IAudioMeterInformation).GUID;
                output.Activate(ref id,AllContexts,IntPtr.Zero,out meter);
                long next=clock.ElapsedMilliseconds;
                while (next<Limit && !done.WaitOne(0))
                {
                    float peak;
                    meter.GetPeakValue(out peak);
                    if (Single.IsNaN(peak) || peak<0 || peak>1) throw new InvalidDataException();
                    Console.WriteLine(String.Format(CultureInfo.InvariantCulture,"{0} {1:F9}",
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),peak));
                    next+=Interval;
                    long elapsed=clock.ElapsedMilliseconds;
                    if (next<elapsed) next=elapsed+Interval;
                    if (done.WaitOne((int)Math.Max(0,Math.Min(next,Limit)-elapsed))) break;
                }
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("AudioPeak 0x"+error.HResult.ToString("X8",CultureInfo.InvariantCulture));
                return 1;
            }
            finally
            {
                if (meter!=null) Marshal.ReleaseComObject(meter);
                if (output!=null) Marshal.ReleaseComObject(output);
                if (devices!=null) Marshal.ReleaseComObject(devices);
            }
        }
    }
}
