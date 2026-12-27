using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace G604
{
    // Windows HID++ long-report channel. This identifies the receiver only.
    // The caller must identify the paired mouse before issuing any changes.
    internal sealed class Transport : IDisposable
    {
        const int ReportSize = 20;
        const byte Device = 1;
        const int TimeoutMs = 1800;
        const uint ShareReadWrite = 3, OpenExisting = 3, OverlappedFlag = 0x40000000;
        const uint ReadWrite = 0xc0000000;
        const int Pending = 997;
        const string WakeHint = "Wake the G604, select LIGHTSPEED and try Refresh.";
        static int lastId = 4;
        readonly object gate = new object();
        readonly SafeFileHandle file;

        private Transport(SafeFileHandle handle) { file = handle; }

        [DllImport("cfgmgr32.dll", ExactSpelling = true)]
        static extern uint CM_Get_Device_Interface_List_SizeW(out uint count, ref Guid id, IntPtr device, uint flags);
        [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern uint CM_Get_Device_Interface_ListW(ref Guid id, IntPtr device,
            [Out] char[] buffer, uint count, uint flags);
        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr attributes,
            uint creation, uint flags, IntPtr template);
        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")]
        static extern int HidP_GetCaps(IntPtr data, [Out] ushort[] caps);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadFile(SafeFileHandle file, IntPtr data, int size, IntPtr count, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool WriteFile(SafeFileHandle file, IntPtr data, int size, IntPtr count, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetOverlappedResult(SafeFileHandle file, IntPtr ov, out uint bytes, bool wait);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CancelIoEx(SafeFileHandle file, IntPtr ov);

        static IOException Error(string what, int code)
        {
            return new IOException(what + " " + new Win32Exception(code).Message + " " + WakeHint);
        }

        static string[] DevicePaths()
        {
            Guid id = new Guid("4d1e55b2-f16f-11cf-88cb-001111000030");
            for (int i = 0; i < 3; i++)
            {
                uint length;
                if (CM_Get_Device_Interface_List_SizeW(out length, ref id, IntPtr.Zero, 0) != 0)
                    break;
                if (length < 2) return new string[0];
                char[] paths = new char[length];
                uint rc = CM_Get_Device_Interface_ListW(ref id, IntPtr.Zero, paths, length, 0);
                if (rc == 0) return new string(paths).Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                if (rc != 0x1A) break; // CR_BUFFER_SMALL on a hot-plug race.
            }
            throw new IOException("Windows could not list connected HID devices. Try Refresh.");
        }

        static bool IsLongCollection(SafeFileHandle handle)
        {
            IntPtr p;
            if (!HidD_GetPreparsedData(handle, out p))
                throw Error("Cannot identify the receiver.", Marshal.GetLastWin32Error());
            try
            {
                ushort[] caps = new ushort[64];
                if (HidP_GetCaps(p, caps) != 0x00110000)
                    throw new IOException("Cannot read the LIGHTSPEED receiver capabilities. Try Refresh.");
                return caps[0] == 2 && caps[1] == 0xff00 && caps[2] == ReportSize && caps[3] == ReportSize;
            }
            finally { HidD_FreePreparsedData(p); }
        }

        public static Transport Open()
        {
            string found = null;
            foreach (string path in DevicePaths())
            {
                if (!path.StartsWith(@"\\?\hid#vid_046d&pid_c539&mi_02&", StringComparison.OrdinalIgnoreCase))
                    continue;
                using (SafeFileHandle check = CreateFileW(path, 0, ShareReadWrite, IntPtr.Zero,
                                                         OpenExisting, OverlappedFlag, IntPtr.Zero))
                {
                    if (check.IsInvalid) throw Error("Cannot inspect the receiver.", Marshal.GetLastWin32Error());
                    if (!IsLongCollection(check)) continue;
                }
                if (found != null)
                    throw new IOException("More than one C539 receiver is connected. Leave only the G604 receiver connected and refresh.");
                found = path;
            }
            if (found == null) throw new IOException("No C539 LIGHTSPEED receiver found. Connect the G604 USB receiver and refresh.");
            SafeFileHandle h = CreateFileW(found, ReadWrite, ShareReadWrite, IntPtr.Zero,
                                           OpenExisting, OverlappedFlag, IntPtr.Zero);
            try
            {
                if (h.IsInvalid) throw Error("Cannot open the LIGHTSPEED receiver.", Marshal.GetLastWin32Error());
                if (!IsLongCollection(h)) throw new IOException("The connected receiver changed. Try Refresh.");
                return new Transport(h);
            }
            catch { h.Dispose(); throw; }
        }

        // Keep OS-owned memory and the event alive until I/O has *completed*.
        // CancelIoEx only requests cancellation. A delayed driver cannot block
        // the UI or cause the caller to reuse a buffer still in use by Windows.
        sealed class Operation : IDisposable
        {
            readonly ManualResetEvent done = new ManualResetEvent(false);
            readonly IntPtr memory;
            readonly IntPtr packet;
            bool deferred;

            public Operation()
            {
                int ovSize = 3 * IntPtr.Size + 8; // 2 pointers, 2 DWORDs, event handle
                memory = Marshal.AllocHGlobal(ovSize + ReportSize);
                packet = IntPtr.Add(memory, ovSize);
                Marshal.Copy(new byte[ovSize], 0, memory, ovSize);
                Marshal.WriteIntPtr(memory, ovSize - IntPtr.Size, done.SafeWaitHandle.DangerousGetHandle());
            }

            public void Run(SafeFileHandle handle, bool sending, byte[] bytes, int timeout)
            {
                if (sending) Marshal.Copy(bytes, 0, packet, ReportSize);
                bool complete = sending
                    ? WriteFile(handle, packet, ReportSize, IntPtr.Zero, memory)
                    : ReadFile(handle, packet, ReportSize, IntPtr.Zero, memory);
                if (!complete)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != Pending) throw Error("Receiver communication failed.", err);
                    bool finished = false;
                    try { finished = done.WaitOne(timeout); }
                    finally
                    {
                        if (!finished)
                        {
                            CancelIoEx(handle, memory);
                            deferred = true;
                            ThreadPool.RegisterWaitForSingleObject(done, delegate { Release(); },
                                                                    null, Timeout.Infinite, true);
                        }
                    }
                    if (!finished) throw new TimeoutException("No response from the G604. " + WakeHint);
                }
                uint count;
                if (!GetOverlappedResult(handle, memory, out count, false))
                    throw Error("Receiver transfer failed.", Marshal.GetLastWin32Error());
                if (count != ReportSize) throw new IOException("Incomplete response from the receiver. Try Refresh.");
                if (!sending) Marshal.Copy(packet, bytes, 0, ReportSize);
            }

            void Release() { Marshal.FreeHGlobal(memory); done.Dispose(); }
            public void Dispose() { if (!deferred) Release(); }
        }

        static string ErrorCode(byte code)
        {
            switch (code)
            {
                case 1: return "device error";
                case 2: return "invalid argument";
                case 3: return "value out of range";
                case 4: return "hardware issue";
                case 5: return "internal device error";
                case 6: return "invalid feature";
                case 7: return "invalid function";
                case 8: return "device busy";
                case 9: return "unsupported operation";
                default: return "status 0x" + code.ToString("X2");
            }
        }

        public byte[] Request(byte featureIndex, byte functionWithLowNibbleZero, params byte[] data)
        {
            if (data == null || data.Length > 16) throw new ArgumentException("Expected at most 16 parameter bytes.", "data");
            if ((functionWithLowNibbleZero & 15) != 0) throw new ArgumentException("Invalid HID++ function.");
            lock (gate)
            {
                if (file.IsClosed) throw new ObjectDisposedException("Transport");
                // Both HID handles can receive the same reports. A long-lived
                // editor DPI reader must never accept a queued switcher reply.
                int next = Interlocked.Increment(ref lastId) & int.MaxValue;
                int id = Session.IsSwitcher ? 1 + (next % 7) : 8 + (next & 7);
                byte fn = (byte)(functionWithLowNibbleZero | id);
                byte[] packet = new byte[ReportSize];
                packet[0] = 0x11; packet[1] = Device; packet[2] = featureIndex; packet[3] = fn;
                Array.Copy(data, 0, packet, 4, data.Length);
                try
                {
                    Stopwatch clock = Stopwatch.StartNew();
                    using (Operation write = new Operation()) write.Run(file, true, packet, TimeoutMs);
                    for (;;)
                    {
                        int left = TimeoutMs - (int)clock.ElapsedMilliseconds;
                        if (left <= 0) throw new TimeoutException("No matching G604 response. " + WakeHint);
                        using (Operation read = new Operation()) read.Run(file, false, packet, left);
                        if (packet[0] != 0x11 || packet[1] != Device) continue;
                        if (packet[2] == 0xff && packet[3] == featureIndex && packet[4] == fn)
                            throw new IOException("G604 reported " + ErrorCode(packet[5]) +
                                " (HID++ " + featureIndex.ToString("X2") + "/" + functionWithLowNibbleZero.ToString("X2") + ").");
                        if (packet[2] != featureIndex || packet[3] != fn) continue;
                        byte[] result = new byte[16];
                        Array.Copy(packet, 4, result, 0, 16);
                        return result;
                    }
                }
                catch
                {
                    // Never retry a possibly completed write or accept a late
                    // response on a later request after a transport failure.
                    file.Dispose();
                    throw;
                }
            }
        }

        public void Dispose() { lock (gate) file.Dispose(); }
    }
}
