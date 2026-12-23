// Lecture en direct de l'etat de la partie pour le statut Discord : menu / pause / en jeu, a pied ou en
// vehicule. LECTURE SEULE de la memoire de larp.exe (jamais d'ecriture), avec les memes
// adresses que larp utilise lui-meme (crates/larp-hle/src/vehicle.rs), valables pour une seule version
// de l'image du titre : si le hash ne correspond pas, rien n'est lu et le statut reste « En jeu ».
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace ScarlettLauncher
{
    public static class Live
    {
        const string Image = "larp-image-b99f876b74d4a77f.dll"; // image du titre que ces adresses connaissent

        // Adresses relatives a la base de l'image (base preferee 0x140000000).
        const long UI_FRONTEND_ACTIVE = 0x09848c01, USER_PAUSE = 0x0abbe2e0, MENU_PAUSE = 0x0abbe2e1, SYS_PAUSE = 0x07446278;
        const long LOCAL_PLAYER = 0x0ab56e38;
        const long PED_COMP_STRIDE = 0x0abbeecc, PED_COMP_MAP = 0x0abbeed8, PED_COMP_POOLS = 0x0abbeee8;
        const long PED_POOL = 0x0abb6918, ENTITY_POOL_PED = 0x0abbe7d8;
        const long GLOBAL_COMP_REGISTRY = 0x0abbf3b0, GLOBAL_COMP_REG_STRIDE = 0x238, VEH_SEAT_COMP_SLOT_OFF = 0x77;
        const int PED_COMP_VEH_ALT = 0x46, PED_COMP_VEHICLE = 0x47;
        const byte ENTITY_TYPE_VEHICLE = 2, ENTITY_TYPE_PED = 3;
        const uint INVALID_IDX = 0x1ffff;

        [DllImport("kernel32")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32")] static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr size, out IntPtr read);
        [DllImport("psapi", CharSet = CharSet.Unicode)] static extern bool EnumProcessModulesEx(IntPtr h, [Out] IntPtr[] mods, int cb, out int needed, int filter);
        [DllImport("psapi", CharSet = CharSet.Unicode)] static extern int GetModuleBaseName(IntPtr h, IntPtr mod, System.Text.StringBuilder name, int size);

        static int pid;
        static IntPtr h = IntPtr.Zero;
        static long baseAddr;
        static readonly byte[] buf = new byte[8];

        // Phrase courte pour Discord, ou "" si l'etat n'est pas lisible (autre version, larp absent...).
        public static string Describe()
        {
            try
            {
                if (!Attach()) return "";
                if (U8(baseAddr + UI_FRONTEND_ACTIVE) != 0) return "Au menu";
                if (U8(baseAddr + USER_PAUSE) != 0 || U8(baseAddr + MENU_PAUSE) != 0 || U8(baseAddr + SYS_PAUSE) != 0) return "En pause";
                long player = U64(baseAddr + LOCAL_PLAYER);
                if (!PtrOk(player) || U8(player + 0x30) != ENTITY_TYPE_PED) return "";
                uint handle = U32(player + 0x9c);
                string where;
                long veh = VehicleOf(player, handle);
                if (veh == 0) where = "À pied";
                else
                {
                    int kind = VehicleKind(veh); // 1 avion, 5 helico, 6 dirigeable, autre = vehicule
                    string what = kind == 1 ? "un avion" : kind == 5 ? "un hélico" : kind == 6 ? "un dirigeable" : null;
                    if (IsDriver(veh, player)) where = what == null ? "Au volant" : "Aux commandes d'" + what;
                    else where = what == null ? "Passager d'un véhicule" : "Passager d'" + what;
                }
                return where;
            }
            catch { Detach(); return ""; }
        }

        // ---- mission et progression
        const long MISSION_CODE = 0x078ccd80;   // u32 : mission de la derniere sauvegarde demandee par le script (bits 8..17 = numero)
        const long MISSION_TABLE = 0x07bdbff0;  // u64 -> {+0x20 u64 tableau de fiches, +0x28 u16 nombre} ; fiche : +0x08 numero, +0x0C cle du titre
        const long COMPLETION = 0x0856c700;     // f32 : % de completion (0..100)
        const long TXT_POOL = 0x0ab44380, TXT_SLOTS = 0x0ab44480, TXT_NACTIVE = 0x0ab4449c, TXT_ACTIVE = 0x0ab444a0;
        static readonly Dictionary<uint, string> titles = new Dictionary<uint, string>();

        // Titre de la mission en cours, dans la langue du jeu, lu dans les textes du jeu ; null si inconnu.
        public static string Mission()
        {
            try
            {
                if (!Attach()) return null;
                uint id = (U32(baseAddr + MISSION_CODE) >> 8) & 0x3ff;
                if (id == 0) return null;
                if (titles.TryGetValue(id, out var t)) return t;
                long g = U64(baseAddr + MISSION_TABLE);
                if (!PtrOk(g)) return null;
                long arr = U64(g + 0x20);
                int n = U16(g + 0x28);
                if (!PtrOk(arr) || n > 1024) return null;
                for (int i = 0; i < n; i++)
                {
                    long rec = U64(arr + 8L * i);
                    if (PtrOk(rec) && U32(rec + 8) == id) { t = Text(U32(rec + 0xc)); break; }
                }
                if (t != null) titles[id] = t; // la table des textes peut ne pas etre prete : on ne retient que les reussites
                return t;
            }
            catch { Detach(); return null; }
        }

        // % de completion de la partie (0 si inconnu).
        public static float Completion()
        {
            try
            {
                if (!Attach()) return 0;
                Read(baseAddr + COMPLETION, 4);
                var f = BitConverter.ToSingle(buf, 0);
                return f > 0 && f <= 100 ? f : 0;
            }
            catch { Detach(); return 0; }
        }

        // Texte du jeu pour une cle (table de hachage des fichiers de textes charges, comme le jeu la parcourt).
        static string Text(uint key)
        {
            long pool = baseAddr + TXT_POOL;
            long pbase = U64(pool + 0x38);
            uint esz = U32(pool + 0x40), first = U32(pool + 8);
            long slots = U64(baseAddr + TXT_SLOTS), act = U64(baseAddr + TXT_ACTIVE);
            int nact = (int)U32(baseAddr + TXT_NACTIVE);
            if (!PtrOk(pbase) || !PtrOk(slots) || !PtrOk(act) || nact < 0 || nact > 4096 || esz == 0 || esz > 0x1000) return null;
            for (int i = nact - 1; i >= 0; i--)
            {
                long src = U64(slots + 8L * (long)((ulong)U64(act + 8L * i) >> 32));
                if (!PtrOk(src)) continue;
                int k = (int)U32(src + 4);
                long lst = U64(src + 8);
                if (k < 0 || k > 256 || !PtrOk(lst)) continue;
                for (int j = k - 1; j >= 0; j--)
                {
                    uint idx = ((U32(lst + 8L * j + 4) & 0xfffffff) - first) & 0x3fffff;
                    long p = U64(pbase + idx * esz);
                    if (!PtrOk(p)) continue;
                    long map = U64(p);
                    if (!PtrOk(map)) continue;
                    var s = Lookup(map, key);
                    if (s != null) return s;
                }
            }
            return null;
        }

        // Groupes de 272 octets : 16 octets de controle (cle & 0x7F, 0x80 = vide) puis 16 cases {u32 cle, u32 0, u64 -> {vtable, char* texte}}.
        static string Lookup(long map, uint key)
        {
            uint ng = U32(map);
            long groups = U64(map + 8);
            if (ng == 0 || ng > (1u << 20) || (ng & (ng - 1)) != 0 || !PtrOk(groups)) return null;
            uint g = (key >> 7) & (ng - 1);
            var grp = new byte[272];
            for (uint tries = 0; tries < ng; tries++, g = (g + 1) & (ng - 1))
            {
                ReadInto(groups + g * 272L, grp);
                bool empty = false;
                for (int s = 0; s < 16; s++)
                {
                    if (grp[s] == 0x80) empty = true;
                    if (grp[s] == (key & 0x7f) && BitConverter.ToUInt32(grp, 16 + 16 * s) == key)
                    {
                        long ent = BitConverter.ToInt64(grp, 24 + 16 * s);
                        return PtrOk(ent) ? Utf8(U64(ent + 8)) : null;
                    }
                }
                if (empty) return null;
            }
            return null;
        }

        static string Utf8(long a)
        {
            if (a < 0x10000 || (a >> 47) != 0) return null;
            var bytes = new List<byte>();
            var chunk = new byte[64];
            while (bytes.Count < 512)
            {
                ReadInto(a + bytes.Count, chunk);
                int z = Array.IndexOf(chunk, (byte)0);
                bytes.AddRange(z < 0 ? chunk : chunk.Take(z));
                if (z >= 0) break;
            }
            var s = System.Text.Encoding.UTF8.GetString(bytes.ToArray()).Replace(' ', ' ').Trim();
            return s == "" ? null : s;
        }

        static void ReadInto(long a, byte[] dst)
        {
            if (!ReadProcessMemory(h, new IntPtr(a), dst, new IntPtr(dst.Length), out IntPtr r) || r.ToInt64() != dst.Length) throw new InvalidOperationException();
        }

        // Programme qui fait tourner le jeu : « larp », ou « vodka » (base sur larp, meme image du titre).
        public static string Target = "larp";

        // Vrai quand le titre est charge, meme dans une version que ces adresses ne connaissent pas
        // (le statut reste alors « En jeu », comme avec larp).
        public static bool Ready() { try { titleSeen = false; return Attach() || titleSeen; } catch { return false; } }
        static bool titleSeen;

        // ---- trouver larp.exe (ou vodka.exe) et l'image du titre
        static bool Attach()
        {
            if (h != IntPtr.Zero)
            {
                try { if (!Process.GetProcessById(pid).HasExited) return true; } catch { }
                Detach();
            }
            // Il peut y avoir plusieurs processus du meme nom : on garde celui qui a charge le titre.
            foreach (var p in Process.GetProcessesByName(Target))
                using (p) if (AttachTo(p)) return true;
            return false;
        }

        static bool AttachTo(Process p)
        {
            var hp = OpenProcess(0x1000 | 0x10, false, p.Id); // QUERY_LIMITED_INFORMATION | VM_READ : lecture seule
            if (hp == IntPtr.Zero) return false;
            var mods = new IntPtr[2048];
            if (EnumProcessModulesEx(hp, mods, mods.Length * IntPtr.Size, out int need, 0x02))
            {
                var sb = new System.Text.StringBuilder(260);
                for (int i = 0; i < Math.Min(need / IntPtr.Size, mods.Length); i++)
                {
                    sb.Clear();
                    GetModuleBaseName(hp, mods[i], sb, sb.Capacity);
                    if (sb.ToString().StartsWith("larp-image-", StringComparison.OrdinalIgnoreCase)) titleSeen = true;
                    if (string.Equals(sb.ToString(), Image,StringComparison.OrdinalIgnoreCase))
                    {
                        h = hp; pid = p.Id; baseAddr = mods[i].ToInt64();
                        return true;
                    }
                }
            }
            CloseHandle(hp); // image pas (encore) chargee, ou autre version : on reessaiera plus tard
            return false;
        }

        public static void Detach()
        {
            if (h != IntPtr.Zero) CloseHandle(h);
            h = IntPtr.Zero; baseAddr = 0; pid = 0; titles.Clear();
        }

        // ---- lecture
        static bool PtrOk(long a) => a >= 0x10000 && (a >> 47) == 0 && (a & 3) == 0;
        static void Read(long a, int n)
        {
            if (!ReadProcessMemory(h, new IntPtr(a), buf, new IntPtr(n), out IntPtr r) || r.ToInt64() != n) throw new InvalidOperationException();
        }
        static byte U8(long a) { Read(a, 1); return buf[0]; }
        static ushort U16(long a) { Read(a, 2); return BitConverter.ToUInt16(buf, 0); }
        static uint U32(long a) { Read(a, 4); return BitConverter.ToUInt32(buf, 0); }
        static long U64(long a) { Read(a, 8); return BitConverter.ToInt64(buf, 0); }

        // ---- meme logique que larp (vehicle.rs)
        static long Slot(long entIdx, long stride, long map, long pools, int comp, out long size)
        {
            size = 0;
            if (entIdx == INVALID_IDX || stride < 1 || stride > 512 || comp >= stride || map < 0x10000 || (map & 1) != 0 || !PtrOk(pools)) return 0;
            ushort slot = U16(map + (entIdx * stride + comp) * 2);
            if (slot == 0xffff) return 0;
            long pool = U64(pools + comp * 16);
            size = U64(pools + comp * 16 + 8);
            if (!PtrOk(pool) || size < 1 || size > 0x40000) return 0;
            long c = pool + slot * size;
            return PtrOk(c) ? c : 0;
        }

        static long PedComp(uint handle, int comp, out long size)
        {
            size = 0;
            if ((handle & 0x3e0000) != 0x60000) return 0;
            return Slot(handle & INVALID_IDX, U32(baseAddr + PED_COMP_STRIDE), U64(baseAddr + PED_COMP_MAP), U64(baseAddr + PED_COMP_POOLS), comp, out size);
        }

        static long VehicleOf(long player, uint handle)
        {
            long c = PedComp(handle, PED_COMP_VEHICLE, out _);
            if (c != 0)
            {
                uint flags = U32(c + 0x10);
                long veh = U64(c + 0x898);
                if ((flags & 0x20) != 0 && PtrOk(veh) && U8(veh + 0x30) == ENTITY_TYPE_VEHICLE) return veh;
            }
            c = PedComp(handle, PED_COMP_VEH_ALT, out _);
            if (c != 0 && (U8(c + 0xdb2) & 1) != 0)
            {
                long veh = U64(c + 0xda0);
                if (PtrOk(veh) && U8(veh + 0x30) == ENTITY_TYPE_VEHICLE) return veh;
            }
            return 0;
        }

        static int VehicleKind(long veh)
        {
            veh &= ~0xfL;
            long model = U64(veh + 0x20);
            if (!PtrOk(model) || (U8(model + 0x99) & 7) != 5) return -1;
            return (int)U32(model + 0x1dc);
        }

        static bool IsDriver(long veh, long player)
        {
            uint vh = U32(veh + 0x9c);
            if ((vh & 0x3e0000) != 0x40000) return false;
            long reg = baseAddr + GLOBAL_COMP_REGISTRY + ((vh >> 17) & 0x1f) * GLOBAL_COMP_REG_STRIDE;
            byte slot = U8(reg + VEH_SEAT_COMP_SLOT_OFF);
            if (slot == 0xff) return false;
            long seat = Slot(vh & INVALID_IDX, U32(reg + 0x14), U64(reg + 0x20), U64(reg + 0x30), slot, out _);
            if (seat == 0) return false;
            long mgr = seat + 0x40;
            int driverSeat = U8(mgr);
            if (driverSeat > 0x0f) return false;
            return PedFromRef(U32(mgr + 0x44 + driverSeat * 4)) == player;
        }

        static long PedFromRef(uint r)
        {
            uint idx = r & INVALID_IDX;
            if (idx == INVALID_IDX) return 0;
            long pool = U64(baseAddr + PED_POOL);
            if (!PtrOk(pool)) pool = U64(baseAddr + ENTITY_POOL_PED);
            if (!PtrOk(pool)) return 0;
            long storage = U64(pool), flagsPtr = U64(pool + 0x28);
            long size = U32(pool + 8);
            uint occ = U32(pool + 0x30);
            if (!PtrOk(storage) || !PtrOk(flagsPtr) || occ == 0 || size < 1 || size > 0x40000) return 0;
            uint flag = U32(flagsPtr + idx * 4L);
            if ((flag & occ) != occ || (flag & 0x07fe0000) != (r & 0xfffe0000)) return 0;
            long ped = storage + idx * size;
            return PtrOk(ped) && U8(ped + 0x30) == ENTITY_TYPE_PED ? ped : 0;
        }
    }
}
