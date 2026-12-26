// DscReset - resets a Synaptics VMM7100 DP->HDMI adapter over DisplayPort AUX, without VmmDPTool64.
// Same request as that tool's "Reset board" button: event 0xF5 written to the chip's software-interrupt
// register. It only touches running state; it has no code to read, erase or write the adapter's flash.
//
//   DscReset.exe              reset the adapter
//   DscReset.exe --if-needed  reset only if the adapter is currently hiding DSC or FEC
//   DscReset.exe --status     report only, never reset
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class DscReset
{
    // ---- NVAPI ----
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr Query(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DInit();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DEnum(uint index, out IntPtr display);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DName(IntPtr display, [Out] byte[] name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DId(byte[] name, out uint displayId);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DAux(IntPtr display, [In, Out] byte[] p, uint size);
    static T Fn<T>(uint id) where T : class
    {
        IntPtr p = Query(id);
        if (p == IntPtr.Zero) throw new Exception("NVIDIA driver does not offer function 0x" + id.ToString("X8"));
        return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
    }
    static DAux aux;
    static IntPtr hDisplay; static uint displayId;

    static int AuxOnce(bool write, uint addr, byte[] data, int off, int n)
    {
        byte[] p = new byte[0x68];                                   // NV_DP_AUX_CHANNEL_CONTROL v2
        BitConverter.GetBytes(0x20068u).CopyTo(p, 0);
        BitConverter.GetBytes(displayId).CopyTo(p, 4);
        BitConverter.GetBytes(write ? 0u : 1u).CopyTo(p, 8);
        BitConverter.GetBytes(addr).CopyTo(p, 0xC);
        BitConverter.GetBytes((uint)(n - 1)).CopyTo(p, 0x20);
        if (write) Array.Copy(data, off, p, 0x10, n);
        int rc = aux(hDisplay, p, 0x68);
        if (rc != 0) return rc;
        int st = BitConverter.ToInt32(p, 0x24);
        if (st != 0) return st;
        if (!write)
        {
            if (BitConverter.ToUInt32(p, 0x20) < (uint)(n - 1)) return -1000;   // short read
            Array.Copy(p, 0x10, data, off, n);
        }
        return 0;
    }
    static void Aux(bool write, uint addr, byte[] data)
    {
        for (int o = 0; o < data.Length; o += 16)
        {
            int n = Math.Min(16, data.Length - o), rc = 0;
            for (int t = 0; t < 5; t++) { rc = AuxOnce(write, addr + (uint)o, data, o, n); if (rc == 0) break; Thread.Sleep(20); }
            if (rc != 0) throw new Exception(string.Format("AUX {0} at DPCD 0x{1:X} failed ({2})", write ? "write" : "read", addr + o, rc));
        }
    }
    static byte[] Rd(uint addr, int n) { byte[] b = new byte[n]; Aux(false, addr, b); return b; }

    // ---- Synaptics mailbox: 4B0 id, 4B1 enabled, 4B2 command, 4B3 result, 4B8 length, 4BC address, 4C0 data ----
    static int Command(byte cmd, uint addr, int len, byte[] send)
    {
        if (send != null) Aux(true, 0x4C0, send);
        Aux(true, 0x4BC, BitConverter.GetBytes(addr));
        Aux(true, 0x4B8, BitConverter.GetBytes(len));
        Aux(true, 0x4B2, new byte[] { (byte)(cmd | 0x80) });
        DateTime end = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < end) { byte[] s = Rd(0x4B2, 2); if ((s[0] & 0x80) == 0) return s[1]; Thread.Sleep(5); }
        throw new Exception("adapter did not answer command 0x" + cmd.ToString("X2"));
    }
    static void EnableMailbox()
    {
        if (Rd(0x4B1, 1)[0] == 1) return;
        int r = Command(0x01, 0, 5, Encoding.ASCII.GetBytes("PRIUS"));
        if (r != 0) throw new Exception("adapter refused the command channel (" + r + ")");
    }
    const uint RegSwInterrupt = 0x2020021C, RegBootStatus = 0x2020022C;
    static uint ReadReg(uint addr)
    {
        int r = Command(0x31, addr, 4, null);
        if (r != 0) throw new Exception(string.Format("register 0x{0:X8} read refused ({1})", addr, r));
        return BitConverter.ToUInt32(Rd(0x4C0, 4), 0);
    }

    // ---- helpers ----
    static readonly string LogPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reset.log");
    static void Log(string s)
    {
        try { File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + "\r\n"); } catch (IOException) { }
    }
    static string Hex(byte[] b) { return BitConverter.ToString(b); }

    static bool FindAdapter(out string info)
    {
        info = "no NVIDIA display found"; hDisplay = IntPtr.Zero;
        DEnum en = Fn<DEnum>(0x9ABDD40D); DName nm = Fn<DName>(0x22A78B05); DId id = Fn<DId>(0xAE457190);
        IntPtr found = IntPtr.Zero; uint foundId = 0; int hits = 0; IntPtr h; string hit = null;
        for (uint i = 0; en(i, out h) == 0; i++)
        {
            byte[] name = new byte[64]; uint did;
            if (nm(h, name) != 0 || id(name, out did) != 0) continue;
            hDisplay = h; displayId = did;
            string n = Encoding.ASCII.GetString(name).TrimEnd('\0');
            byte[] d;
            try { d = Rd(0x500, 12); } catch (Exception e) { info = n + ": " + e.Message; continue; }   // not DisplayPort, or not ready
            string dev = Encoding.ASCII.GetString(d, 3, 6).TrimEnd('\0');
            string t = string.Format("{0} branch {1} \"{2}\" fw {3}.{4:X2}", n, Hex(new[] { d[0], d[1], d[2] }), dev, d[10], d[11]);
            info = t;
            if (d[0] == 0x90 && d[1] == 0xCC && d[2] == 0x24) { hits++; found = h; foundId = did; hit = t; }
        }
        if (hits > 1) throw new Exception("more than one Synaptics adapter found; not guessing");
        if (hits == 0) return false;
        hDisplay = found; displayId = foundId; info = hit; return true;
    }
    // Reads the DSC/FEC bytes, but only once the link is trained. The driver reads them itself before
    // training, so by then our read cannot be the early one that triggers the firmware bug.
    static bool? DscVisible(out string text)
    {
        int lanes = Rd(0x101, 1)[0] & 0x1F; byte[] st = Rd(0x202, 2);
        bool up = lanes == 4 ? (st[0] == 0x77 && st[1] == 0x77) : lanes == 2 ? st[0] == 0x77 : lanes == 1 && (st[0] & 7) == 7;
        if (!up) { text = string.Format("link not trained yet ({0} lanes, status {1})", lanes, Hex(st)); return null; }
        byte dsc = Rd(0x60, 1)[0], fec = Rd(0x90, 1)[0], on = Rd(0x160, 1)[0];
        text = string.Format("DSC cap 0x{0:X2}, FEC cap 0x{1:X2}, DSC enable 0x{2:X2}", dsc, fec, on);
        return (dsc & 1) != 0 && (fec & 1) != 0;
    }
    static bool Wait(int seconds, out string info)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(seconds); info = "";
        while (true)
        {
            if (FindAdapter(out info)) return true;
            if (DateTime.UtcNow > end) return false;
            Thread.Sleep(1000);
        }
    }

    static int Main(string[] args)
    {
        bool status = false, ifNeeded = false;
        foreach (string a in args)
        {
            if (a == "--status") status = true;
            else if (a == "--if-needed") ifNeeded = true;
            else { Log("FAILED: unknown option " + a); return 2; }
        }
        bool created;
        // VmmDPTool64 holds this same mutex while open, so we can never interrupt it mid-flash.
        using (Mutex m = new Mutex(false, "PriusTool", out created))
        {
            try
            {
                if (!created) throw new Exception("VmmDPTool64 (or another copy of this program) is open");
                int rc = Fn<DInit>(0x0150E828)();
                if (rc != 0) throw new Exception("NVAPI init failed (" + rc + ")");
                aux = Fn<DAux>(0x8EB56969);

                string info, dsc;
                if (!Wait(status ? 3 : 30, out info)) throw new Exception("adapter not found: " + info);
                Log((status ? "Status: " : "Adapter: ") + info);
                bool? ok = DscVisible(out dsc);
                // Give a link that is still coming up a moment, so a good boot is not reset for nothing.
                for (int i = 0; ifNeeded && ok == null && i < 10; i++) { Thread.Sleep(1000); ok = DscVisible(out dsc); }
                Log("Before: " + dsc);

                EnableMailbox();
                uint boot = ReadReg(RegBootStatus);
                Log(string.Format("Chip status 0x{0:X8}", boot));
                if (status) return 0;
                if (ifNeeded && ok == true) { Log("DSC is available, reset not needed."); return 0; }
                if ((boot & 0x80) != 0) throw new Exception("chip is in bootloader mode, reset not sent");

                Aux(true, 0x4C0, new byte[] { 0xF5, 0, 0, 0 });
                Aux(true, 0x4BC, BitConverter.GetBytes(RegSwInterrupt));
                Aux(true, 0x4B8, BitConverter.GetBytes(4));
                Aux(true, 0x4B2, new byte[] { 0x21 | 0x80 });
                Log("Reset sent.");

                Thread.Sleep(4000);
                if (!Wait(30, out info)) throw new Exception("adapter did not come back within 30 s: " + info);
                // We enabled the mailbox above; only a real chip reset turns it off again.
                if (Rd(0x4B1, 1)[0] != 0) throw new Exception("request was sent but the chip did not reset");
                Log("Chip reset confirmed.");
                for (int i = 0; i < 20; i++) { ok = DscVisible(out dsc); if (ok != null) break; Thread.Sleep(1000); }
                Log("After: " + dsc + (ok == true ? "  -> OK" : ok == false ? "  -> DSC still missing" : "  -> could not check"));
                return ok == true ? 0 : 3;
            }
            catch (Exception e) { Log("FAILED: " + e.Message); return 1; }
        }
    }
}
