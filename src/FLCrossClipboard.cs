// FL Cross Clipboard v4 - portapapeles del Piano Roll compartido entre ventanas de FL Studio
//
// 100% nativo: tu Ctrl+C y tu Ctrl+V son los de FL. No hay scripts, menus ni ventanas.
//  - Ctrl+C / Ctrl+X en una ventana de FL: FL copia como siempre; este programa lee
//    (solo lectura) el portapapeles interno de esa ventana y se guarda las notas.
//  - Ctrl+V en el Piano Roll de OTRA ventana de FL: justo antes de que FL procese la tecla,
//    el portapapeles interno de esa ventana se apunta temporalmente a las notas guardadas,
//    FL pega con su propio Ctrl+V nativo, y enseguida se restauran sus valores originales
//    (FL nunca libera ni conserva memoria ajena).
//
// Portapapeles interno de FL (FLEngine_x64.dll, seccion .bss): tres punteros consecutivos a
// listas {vtable, data*, itemSize:i32, count:i32, a:i32, b:i32} con itemSize 12 / 24 / 80.
// La de 24 bytes son las notas (mismo formato que en los .flp). 0x18 bytes antes del primer
// puntero hay un entero con el tipo de contenido (2 = notas).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("FL Cross Clipboard")]
[assembly: System.Reflection.AssemblyVersion("4.0.0.0")]

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        bool created;
        using (var mutex = new Mutex(true, "FLCrossClipboard_SingleInstance", out created))
        {
            if (!created) return;
            Application.EnableVisualStyles();
            Application.Run(new TrayApp(args));
        }
    }
}

// ------------------------------------------------------------------ acceso a memoria de FL
class FLClip
{
    [StructLayout(LayoutKind.Sequential)]
    struct IMAGE_SECTION_HEADER
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] Name;
        public uint VirtualSize, VirtualAddress, SizeOfRawData, PointerToRawData, PointerToRelocations,
                    PointerToLinenumbers;
        public ushort NumberOfRelocations, NumberOfLinenumbers;
        public uint Characteristics;
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr h, IntPtr a, byte[] b, IntPtr n, out IntPtr r);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr h, IntPtr a, byte[] b, IntPtr n, out IntPtr r);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr h, IntPtr a, IntPtr size, uint type, uint prot);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr h, IntPtr a, IntPtr size, uint type);

    const uint PROCESS_VM_READ = 0x10, PROCESS_VM_WRITE = 0x20, PROCESS_VM_OPERATION = 0x8, PROCESS_QUERY_INFORMATION = 0x400;
    public const int TYPE_NOTES = 2;

    public readonly int Pid;
    public readonly IntPtr Handle;
    readonly long slotNotes;   // direccion del puntero a la lista de notas
    readonly long typeAddr;    // direccion del tipo de contenido

    FLClip(int pid, IntPtr h, long slot, long type) { Pid = pid; Handle = h; slotNotes = slot; typeAddr = type; }

    static readonly Dictionary<string, long> rvaCache = new Dictionary<string, long>();

    public static FLClip Open(int pid, bool write, Action<string> log)
    {
        uint access = PROCESS_VM_READ | PROCESS_QUERY_INFORMATION | (write ? PROCESS_VM_WRITE | PROCESS_VM_OPERATION : 0);
        IntPtr h = OpenProcess(access, false, pid);
        if (h == IntPtr.Zero) { log("OpenProcess fallo " + Marshal.GetLastWin32Error()); return null; }
        try
        {
            ProcessModule eng = null;
            foreach (ProcessModule m in Process.GetProcessById(pid).Modules)
                if (string.Equals(m.ModuleName, "FLEngine_x64.dll", StringComparison.OrdinalIgnoreCase)) { eng = m; break; }
            if (eng == null) { log("FLEngine_x64.dll no encontrado"); CloseHandle(h); return null; }
            long b = (long)eng.BaseAddress;
            string key = eng.FileName + "|" + eng.ModuleMemorySize + "|" + File.GetLastWriteTimeUtc(eng.FileName).Ticks;
            long rva;
            lock (rvaCache)
            {
                if (!rvaCache.TryGetValue(key, out rva))
                {
                    rva = FindSlot(h, b, eng.FileName, log);
                    if (rva != 0) rvaCache[key] = rva;
                }
            }
            if (rva == 0) { CloseHandle(h); return null; }
            // lista 12 en rva-8, notas en rva, 80 en rva+8; tipo en (rva-8)-0x18
            return new FLClip(pid, h, b + rva, b + rva - 8 - 0x18);
        }
        catch (Exception ex) { log("Open error: " + ex.Message); CloseHandle(h); return null; }
    }

    public void Close() { CloseHandle(Handle); }

    // Busca en la seccion .bss del motor de FL el trio de punteros a listas de 12/24/80 bytes.
    static long FindSlot(IntPtr h, long modBase, string file, Action<string> log)
    {
        uint bssRva = 0, bssSize = 0;
        using (var fs = File.OpenRead(file))
        using (var br = new BinaryReader(fs))
        {
            fs.Position = 0x3C; int pe = br.ReadInt32();
            fs.Position = pe + 6; int nsec = br.ReadUInt16();
            fs.Position = pe + 20; int optSize = br.ReadUInt16();
            long secPos = pe + 24 + optSize;
            for (int i = 0; i < nsec; i++)
            {
                fs.Position = secPos + i * 40;
                string name = Encoding.ASCII.GetString(br.ReadBytes(8)).TrimEnd('\0');
                uint vsize = br.ReadUInt32(), va = br.ReadUInt32();
                if (name == ".bss") { bssRva = va; bssSize = vsize; break; }
            }
        }
        if (bssRva == 0) { log(".bss no encontrada"); return 0; }

        byte[] bss = ReadBytes(h, modBase + bssRva, (int)bssSize, true);
        for (int i = 8; i + 16 <= bss.Length; i += 8)
        {
            long p1 = BitConverter.ToInt64(bss, i - 8), p2 = BitConverter.ToInt64(bss, i), p3 = BitConverter.ToInt64(bss, i + 8);
            if (p2 - p1 != 0x60 || p3 - p2 != 0x60 || p1 < 0x10000 || p1 > 0x7FFFFFFFFFFF) continue;
            byte[] o1 = ReadBytes(h, p1, 0x18, false), o2 = ReadBytes(h, p2, 0x18, false), o3 = ReadBytes(h, p3, 0x18, false);
            if (o1 == null || o2 == null || o3 == null) continue;
            if (BitConverter.ToInt32(o1, 0x10) == 12 && BitConverter.ToInt32(o2, 0x10) == 24 && BitConverter.ToInt32(o3, 0x10) == 80)
            {
                long rva = bssRva + i;
                log("portapapeles de FL en FLEngine+0x" + rva.ToString("X"));
                return rva;
            }
        }
        log("no se encontro el portapapeles de FL");
        return 0;
    }

    static byte[] ReadBytes(IntPtr h, long addr, int n, bool tolerant)
    {
        var buf = new byte[n];
        IntPtr r;
        if (ReadProcessMemory(h, (IntPtr)addr, buf, (IntPtr)n, out r)) return buf;
        if (!tolerant) return null;
        for (int o = 0; o < n; o += 0x1000)
        {
            int len = Math.Min(0x1000, n - o);
            var c = new byte[len];
            if (ReadProcessMemory(h, (IntPtr)(addr + o), c, (IntPtr)len, out r)) Array.Copy(c, 0, buf, o, len);
        }
        return buf;
    }

    byte[] Read(long addr, int n) { return ReadBytes(Handle, addr, n, false); }

    void Write(long addr, byte[] data)
    {
        IntPtr r;
        if (!WriteProcessMemory(Handle, (IntPtr)addr, data, (IntPtr)data.Length, out r))
            throw new Exception("WriteProcessMemory " + Marshal.GetLastWin32Error());
    }

    long ListObject()
    {
        byte[] p = Read(slotNotes, 8);
        return p == null ? 0 : BitConverter.ToInt64(p, 0);
    }

    // Lee las notas copiadas. Devuelve null si el portapapeles no contiene notas.
    public ClipData ReadNotes()
    {
        byte[] t = Read(typeAddr, 4);
        if (t == null || BitConverter.ToInt32(t, 0) != TYPE_NOTES) return null;
        long obj = ListObject();
        if (obj == 0) return null;
        byte[] hdr = Read(obj, 0x20);
        if (hdr == null || BitConverter.ToInt32(hdr, 0x10) != 24) return null;
        long data = BitConverter.ToInt64(hdr, 8);
        int count = BitConverter.ToInt32(hdr, 0x14);
        if (data == 0 || count <= 0 || count > 2000000) return null;
        byte[] notes = Read(data, count * 24);
        if (notes == null) return null;
        var tail = new byte[16];
        Array.Copy(hdr, 0x10, tail, 0, 16);
        return new ClipData { Pid = Pid, Notes = notes, Count = count, HeaderTail = tail };
    }

    // Apunta el portapapeles de esta ventana a 'clip'. Devuelve el estado para Restore().
    public SwapState Inject(ClipData clip)
    {
        long obj = ListObject();
        if (obj == 0) throw new Exception("lista no encontrada");
        byte[] orig = Read(obj + 8, 24);
        byte[] origType = Read(typeAddr, 4);
        if (orig == null || origType == null) throw new Exception("no se pudo leer el portapapeles");
        if (BitConverter.ToInt32(orig, 8) != 24) throw new Exception("estructura inesperada");

        long buf = (long)VirtualAllocEx(Handle, IntPtr.Zero, (IntPtr)(clip.Notes.Length + 4096), 0x3000, 0x04);
        if (buf == 0) throw new Exception("VirtualAllocEx " + Marshal.GetLastWin32Error());
        Write(buf, clip.Notes);

        var nh = new byte[24];
        Array.Copy(BitConverter.GetBytes(buf), 0, nh, 0, 8);
        Array.Copy(clip.HeaderTail, 0, nh, 8, 16);
        Write(obj + 8, nh);
        Write(typeAddr, BitConverter.GetBytes(TYPE_NOTES));
        return new SwapState { Obj = obj, Orig = orig, OrigType = origType, Buffer = buf, Injected = nh };
    }

    public void Restore(SwapState s)
    {
        byte[] now = Read(s.Obj + 8, 24);
        // Solo restaurar si FL no ha tocado la lista (seguridad extra)
        if (now != null && BitConverter.ToInt64(now, 0) == s.Buffer)
        {
            Write(s.Obj + 8, s.Orig);
            Write(typeAddr, s.OrigType);
        }
    }

    public void FreeBuffer(SwapState s)
    {
        byte[] now = Read(s.Obj + 8, 8);
        if (now != null && BitConverter.ToInt64(now, 0) == s.Buffer) return; // aun en uso: no liberar
        VirtualFreeEx(Handle, (IntPtr)s.Buffer, IntPtr.Zero, 0x8000);
    }
}

class ClipData
{
    public int Pid;
    public byte[] Notes;
    public int Count;
    public byte[] HeaderTail; // itemSize, count, a, b (16 bytes)
}

class SwapState
{
    public long Obj, Buffer;
    public byte[] Orig, OrigType, Injected;
}

// ------------------------------------------------------------------ programa de bandeja
class TrayApp : ApplicationContext
{
    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO
    {
        public int cbSize, flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint tid, ref GUITHREADINFO info);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);

    const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    const uint LLKHF_INJECTED = 0x10, GA_ROOT = 2, GW_CHILD = 5, GW_HWNDNEXT = 2;
    const int VK_C = 0x43, VK_V = 0x56, VK_X = 0x58, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_SHIFT = 0x10, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

    readonly string dataDir, logFile;
    readonly NotifyIcon tray;
    readonly LowLevelKeyboardProc hookProc;
    IntPtr hook = IntPtr.Zero;
    bool enabled = true, debug, allowInjected;
    volatile bool swapping;
    ClipData stored;
    int copySeq;

    public TrayApp(string[] args)
    {
        dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FLCrossClipboard");
        Directory.CreateDirectory(dataDir);
        logFile = Path.Combine(dataDir, "debug.log");
        debug = Array.IndexOf(args, "/debug") >= 0 || File.Exists(Path.Combine(dataDir, "debug.on"));
        allowInjected = File.Exists(Path.Combine(dataDir, "test.injected"));

        var menu = new ContextMenuStrip();
        var toggle = new ToolStripMenuItem("Activo") { Checked = true, CheckOnClick = true };
        toggle.CheckedChanged += delegate
        {
            enabled = toggle.Checked;
            tray.Text = enabled ? "FL Cross Clipboard (activo)" : "FL Cross Clipboard (pausado)";
        };
        menu.Items.Add(toggle);
        menu.Items.Add("Como se usa...", null, delegate { ShowHelp(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir", null, delegate { ExitThread(); });

        tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "FL Cross Clipboard (activo)",
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.DoubleClick += delegate { ShowHelp(); };

        hookProc = HookCallback;
        hook = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, GetModuleHandle(null), 0);
        Log("Iniciado v4 hook=" + hook);
    }

    protected override void ExitThreadCore()
    {
        if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        tray.Visible = false;
        tray.Dispose();
        base.ExitThreadCore();
    }

    void ShowHelp()
    {
        MessageBox.Show(
            "FL Cross Clipboard\n\n" +
            "Ctrl+C en el Piano Roll de un proyecto y Ctrl+V en el Piano Roll de otra ventana de FL.\n" +
            "Se usan el copiar y pegar nativos de FL: las notas se pegan donde FL las pegaria normalmente.\n\n" +
            "Este programa solo comparte el portapapeles de notas entre las ventanas de FL.",
            "FL Cross Clipboard", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    void Log(string s)
    {
        if (!debug) return;
        try { File.AppendAllText(logFile, DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + "\r\n"); } catch { }
    }

    static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
    static string Cls(IntPtr h) { var b = new StringBuilder(256); GetClassName(h, b, 256); return b.ToString(); }
    static string Txt(IntPtr h) { var b = new StringBuilder(512); GetWindowText(h, b, 512); return b.ToString(); }

    static bool IsFLProcess(uint pid)
    {
        try
        {
            string n = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant();
            return n == "fl64" || n == "fl" || n.StartsWith("fl64");
        }
        catch { return false; }
    }

    static bool IsPianoRollForm(IntPtr h)
    {
        return Cls(h) == "TEventEditForm" && Txt(h).StartsWith("Piano roll", StringComparison.OrdinalIgnoreCase);
    }

    // 1 = piano roll, 0 = otra ventana de FL, -1 = no se sabe
    static int ClassifyChain(IntPtr h)
    {
        int guard = 0;
        while (h != IntPtr.Zero && guard++ < 64)
        {
            string c = Cls(h);
            if (c == "TEventEditForm") return IsPianoRollForm(h) ? 1 : 0;
            if (c == "TPluginForm" || c == "TFXForm" || c == "TSampleListForm" || c == "TStepSeqForm" ||
                c == "TChannelRackForm" || c == "TMIDIForm" || c == "TPythonForm" || c == "TMsgForm" ||
                c == "TScriptDialogForm" || c == "TQuickPopupMenuWindow") return 0;
            if (c == "TFruityLoopsMainForm") return -1;
            h = GetParent(h);
        }
        return -1;
    }

    bool PianoRollActive(IntPtr fg, uint tid)
    {
        var gi = new GUITHREADINFO();
        gi.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
        if (GetGUIThreadInfo(tid, ref gi))
        {
            int r = ClassifyChain(gi.hwndFocus);
            if (r >= 0) return r == 1;
        }
        int rf = ClassifyChain(fg);
        if (rf >= 0) return rf == 1;
        Point p;
        if (GetCursorPos(out p))
        {
            IntPtr under = WindowFromPoint(p);
            uint upid, fpid;
            GetWindowThreadProcessId(under, out upid);
            GetWindowThreadProcessId(fg, out fpid);
            if (upid == fpid)
            {
                int ru = ClassifyChain(under);
                if (ru >= 0) return ru == 1;
            }
        }
        IntPtr top = TopmostInnerForm(GetAncestor(fg, GA_ROOT), 0);
        return top != IntPtr.Zero && IsPianoRollForm(top);
    }

    static IntPtr TopmostInnerForm(IntPtr parent, int depth)
    {
        if (parent == IntPtr.Zero || depth > 3) return IntPtr.Zero;
        for (IntPtr c = GetWindow(parent, GW_CHILD); c != IntPtr.Zero; c = GetWindow(c, GW_HWNDNEXT))
        {
            if (!IsWindowVisible(c)) continue;
            string cls = Cls(c);
            if (cls == "TEventEditForm" || cls == "TPluginForm" || cls == "TFXForm" || cls == "TStepSeqForm" || cls == "TChannelRackForm")
                return c;
            if (cls == "TWPControl")
            {
                IntPtr inner = TopmostInnerForm(c, depth + 1);
                if (inner != IntPtr.Zero) return inner;
            }
        }
        return IntPtr.Zero;
    }

    // ---------------- teclado ----------------
    IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && enabled && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
            {
                var k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                bool injected = (k.flags & LLKHF_INJECTED) != 0;
                if ((!injected || allowInjected) && (k.vkCode == VK_C || k.vkCode == VK_V || k.vkCode == VK_X) &&
                    Down(VK_CONTROL) && !Down(VK_MENU) && !Down(VK_SHIFT) && !Down(VK_LWIN) && !Down(VK_RWIN))
                {
                    IntPtr fg = GetForegroundWindow();
                    uint pid;
                    uint tid = GetWindowThreadProcessId(fg, out pid);
                    if (IsFLProcess(pid))
                    {
                        if (swapping)
                        {
                            // Mientras dura el pegado entre ventanas (una fraccion de segundo) no dejamos
                            // que otro Ctrl+C/X/V toque el portapapeles de FL.
                            return (IntPtr)1;
                        }
                        if (k.vkCode == VK_C || k.vkCode == VK_X)
                        {
                            int p = (int)pid;
                            int seq = ++copySeq;
                            // FL copia con su Ctrl+C nativo; leemos el resultado un instante despues
                            Delay(150, delegate { CaptureCopy(p, seq, 0); });
                        }
                        else if (stored != null && stored.Pid != (int)pid && PianoRollActive(fg, tid))
                        {
                            if (InjectForPaste((int)pid, fg))
                                Log("Ctrl+V nativo con notas de pid " + stored.Pid);
                        }
                    }
                }
            }
        }
        catch (Exception ex) { Log("hook error: " + ex.Message); }
        return CallNextHookEx(hook, nCode, wParam, lParam);
    }

    void Delay(int ms, Action a)
    {
        var t = new System.Windows.Forms.Timer { Interval = ms };
        t.Tick += delegate { t.Stop(); t.Dispose(); a(); };
        t.Start();
    }

    void CaptureCopy(int pid, int seq, int attempt)
    {
        if (seq != copySeq) return;
        FLClip fl = FLClip.Open(pid, false, Log);
        if (fl == null) return;
        try
        {
            ClipData c = fl.ReadNotes();
            if (c != null)
            {
                stored = c;
                tray.Text = "FL Cross Clipboard: " + c.Count + " notas copiadas";
                Log("copiadas " + c.Count + " notas de pid " + pid);
            }
            else if (attempt < 3)
            {
                // FL aun no habia terminado de copiar (o no eran notas): reintentar un poco
                Delay(200, delegate { CaptureCopy(pid, seq, attempt + 1); });
            }
        }
        finally { fl.Close(); }
    }

    // Se ejecuta dentro del hook, justo antes de que FL reciba el Ctrl+V.
    bool InjectForPaste(int pid, IntPtr fgWindow)
    {
        FLClip fl = FLClip.Open(pid, true, Log);
        if (fl == null) return false;
        SwapState st;
        try { st = fl.Inject(stored); }
        catch (Exception ex) { Log("inject error: " + ex.Message); fl.Close(); return false; }

        swapping = true;
        IntPtr root = GetAncestor(fgWindow, GA_ROOT);
        var th = new Thread(delegate ()
        {
            try
            {
                // Esperar a que FL procese el Ctrl+V: cuando vuelve a atender mensajes ya pego.
                Thread.Sleep(60);
                IntPtr res;
                SendMessageTimeout(root, 0 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero, 0x0002 /*SMTO_ABORTIFHUNG*/, 5000, out res);
                Thread.Sleep(150);
                SendMessageTimeout(root, 0, IntPtr.Zero, IntPtr.Zero, 0x0002, 5000, out res);
                fl.Restore(st);
                Log("restaurado");
            }
            catch (Exception ex) { Log("restore error: " + ex.Message); }
            finally { swapping = false; }
            try
            {
                Thread.Sleep(3000);
                fl.FreeBuffer(st);
            }
            catch { }
            finally { fl.Close(); }
        });
        th.IsBackground = true;
        th.Start();
        return true;
    }
}
