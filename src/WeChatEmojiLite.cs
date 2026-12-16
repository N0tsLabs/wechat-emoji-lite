// 微信表情导出 · 轻量版
// 单文件 WinForms 程序，依赖 Windows 自带的 .NET Framework 4.x 与 winsqlite3.dll。
// 编译：csc /target:winexe /optimize+ WeChatEmojiLite.cs

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace WeChatEmojiLite
{
    // ==================== 数据模型 ====================

    class EmojiItem
    {
        public string Md5 = "";
        public string Caption = "";
        public byte[] Data;
        public byte[] PreviewData;
        public int Sort;
        public bool Selected = true;
        public Image _preview;

        public string Ext
        {
            get
            {
                if (Data == null || Data.Length < 4) return "bin";
                if (Data[0] == 'G' && Data[1] == 'I' && Data[2] == 'F') return "gif";
                if (Data[0] == 0x89 && Data[1] == 0x50 && Data[2] == 0x4E) return "png";
                if (Data[0] == 0xFF && Data[1] == 0xD8) return "jpg";
                if (Data[0] == 'w' && Data[1] == 'x' && Data[2] == 'g' && Data[3] == 'f') return "wxgf";
                return "bin";
            }
        }

        public Image GetPreview()
        {
            if (_preview == null)
            {
                if (Data != null) _preview = ImageUtil.FirstFrame(Data);
                if (_preview == null && PreviewData != null) _preview = ImageUtil.FirstFrame(PreviewData);
            }
            return _preview;
        }
    }

    class EmojiPack
    {
        public string Name = "";
        public string Subtitle = "";
        public bool IsMine;
        public long Order;
        public List<EmojiItem> Items = new List<EmojiItem>();
        public Image _preview;

        public int SelectedCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Items.Count; i++) if (Items[i].Selected) n++;
                return n;
            }
        }

        public Image GetPreview()
        {
            if (_preview == null && Items.Count > 0)
                _preview = Items[0].GetPreview();
            return _preview;
        }
    }

    class ScanResult
    {
        public string Account = "";
        public List<EmojiPack> Packs = new List<EmojiPack>();
        public int MineCount;
        public string Notice = "";
    }

    // ==================== Win32 ====================

    [StructLayout(LayoutKind.Sequential)]
    struct MBI
    {
        public ulong BaseAddress;
        public ulong AllocationBase;
        public uint AllocationProtect;
        public uint Pad1;
        public ulong RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
        public uint Pad2;
    }

    static class Native
    {
        public const uint MEM_COMMIT = 0x1000;
        public static readonly uint[] Readable = { 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80 };

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadProcessMemory(IntPtr h, UIntPtr addr, byte[] buffer, UIntPtr size, out UIntPtr read);

        [DllImport("kernel32.dll")]
        public static extern UIntPtr VirtualQueryEx(IntPtr h, UIntPtr addr, out MBI mbi, UIntPtr len);

        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr h);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        public static bool ReadableProtect(uint p)
        {
            for (int i = 0; i < Readable.Length; i++) if (Readable[i] == p) return true;
            return false;
        }

        public static List<ulong[]> Regions(IntPtr h)
        {
            var regs = new List<ulong[]>();
            ulong addr = 0;
            while (addr < 0x7FFFFFFFFFFFUL)
            {
                MBI mbi;
                if (VirtualQueryEx(h, (UIntPtr)addr, out mbi, (UIntPtr)Marshal.SizeOf(typeof(MBI))) == UIntPtr.Zero)
                    break;
                if (mbi.State == MEM_COMMIT && ReadableProtect(mbi.Protect) && mbi.RegionSize > 0 && mbi.RegionSize < 200UL * 1024 * 1024)
                    regs.Add(new ulong[] { mbi.BaseAddress, mbi.RegionSize });
                ulong next = mbi.BaseAddress + mbi.RegionSize;
                if (next <= addr) break;
                addr = next;
            }
            return regs;
        }

        public static byte[] Read(IntPtr h, ulong addr, int size)
        {
            if (size <= 0) return null;
            byte[] buf = new byte[size];
            UIntPtr read;
            if (!ReadProcessMemory(h, (UIntPtr)addr, buf, (UIntPtr)size, out read))
                return null;
            int n = (int)read.ToUInt64();
            if (n <= 0) return null;
            if (n == size) return buf;
            byte[] cut = new byte[n];
            Buffer.BlockCopy(buf, 0, cut, 0, n);
            return cut;
        }
    }

    // ==================== 图片 ====================

    static class ImageUtil
    {
        public static Image FirstFrame(byte[] data)
        {
            try
            {
                using (var ms = new MemoryStream(data))
                using (var img = Image.FromStream(ms))
                {
                    try
                    {
                        int frames = img.GetFrameCount(System.Drawing.Imaging.FrameDimension.Time);
                        if (frames > 1) img.SelectActiveFrame(System.Drawing.Imaging.FrameDimension.Time, frames / 3);
                    }
                    catch { }
                    var bmp = new Bitmap(img.Width, img.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(img, 0, 0, img.Width, img.Height);
                    }
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // ==================== SQLite（winsqlite3.dll） ====================

    class SqliteDb : IDisposable
    {
        IntPtr _db;
        bool _open;

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int nByte, out IntPtr stmt, IntPtr tail);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_step(IntPtr stmt);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr sqlite3_column_text(IntPtr stmt, int col);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_column_bytes(IntPtr stmt, int col);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern long sqlite3_column_int64(IntPtr stmt, int col);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);

        public SqliteDb(string path)
        {
            byte[] p = Encoding.UTF8.GetBytes(path + "\0");
            if (sqlite3_open_v2(p, out _db, 1, IntPtr.Zero) != 0)
                throw new Exception("无法打开数据库");
            _open = true;
        }

        public List<object[]> Query(string sql, int columns)
        {
            var rows = new List<object[]>();
            IntPtr stmt;
            byte[] b = Encoding.UTF8.GetBytes(sql + "\0");
            if (sqlite3_prepare_v2(_db, b, -1, out stmt, IntPtr.Zero) != 0)
                return rows;
            try
            {
                while (sqlite3_step(stmt) == 100)
                {
                    var row = new object[columns];
                    for (int i = 0; i < columns; i++)
                    {
                        IntPtr p = sqlite3_column_text(stmt, i);
                        if (p == IntPtr.Zero)
                        {
                            row[i] = null;
                        }
                        else
                        {
                            int n = sqlite3_column_bytes(stmt, i);
                            byte[] tmp = new byte[n];
                            Marshal.Copy(p, tmp, 0, n);
                            row[i] = Encoding.UTF8.GetString(tmp);
                        }
                    }
                    rows.Add(row);
                }
            }
            finally
            {
                sqlite3_finalize(stmt);
            }
            return rows;
        }

        public void Dispose()
        {
            if (_open)
            {
                sqlite3_close(_db);
                _open = false;
            }
        }
    }

    // ==================== 扫描核心 ====================

    static class Scanner
    {
        const int PageSize = 4096;
        const int SaltSize = 16;
        const int HmacSize = 64;
        const int Reserve = 80;
        const int BlobMax = 1024;
        const ulong MaxAddr = 0x0000800000000000UL;
        const int Chunk = 32 * 1024 * 1024;

        static readonly byte[] CipherName = Encoding.ASCII.GetBytes("com.Tencent.WCDB.Config.Cipher");
        static readonly byte[] XorMask = Hex("d2c7442458020000004889442450488b450048844c2448488944254048584c24");

        public static ScanResult Scan(Action<string> progress)
        {
            return Scan(progress, null);
        }

        public static ScanResult Scan(Action<string> progress, string manualDataPath)
        {
            var pids = WeChatPids();
            if (pids.Count == 0)
                throw new Exception("没有检测到正在运行的微信。\n请先打开并登录微信，再点“刷新”。");

            bool hasWeixin = false;
            try
            {
                var ps = Process.GetProcessesByName("Weixin");
                hasWeixin = ps.Length > 0;
                foreach (var p in ps) p.Dispose();
            }
            catch { }
            if (!hasWeixin)
                throw new Exception("检测到旧版微信 3.x（WeChat.exe），本工具目前只支持微信 4.x（Weixin.exe）。\n请升级微信后重试。");

            string wechatVer = WeChatVersion(pids);

            progress("正在读取微信进程中的账号信息…");
            SeedMemory mem = ScanPrimaryMemory(pids);
            if (!mem.AnyAccess)
                throw new Exception("无法读取微信进程内存（权限不足）。\n如果微信是以管理员身份运行的，请右键以管理员身份运行本程序；\n或者用普通权限重新启动微信后重试。");
            if (!mem.ReadAny)
                throw new Exception("无法读取微信进程内存（可能被安全软件拦截，或微信权限更高）。\n请尝试以管理员身份运行本程序。");

            progress("正在定位微信账号目录…");
            var candidates = BuildAccountCandidates(mem, manualDataPath, null);

            AccountCandidate active = null;
            byte[] emojiKey = null;
            string wxid = null;
            TryLockAccount(candidates, mem, out active, out emojiKey, out wxid);

            bool hasReferenced = false;
            bool hasManual = false;
            foreach (var c in candidates)
            {
                if (c.Referenced) hasReferenced = true;
                if (c.Manual) hasManual = true;
            }

            bool manualGiven = !string.IsNullOrEmpty(manualDataPath);
            if (active == null && manualGiven && !hasManual)
                throw new Exception("你手动指定的数据目录下没有找到微信 4.x 的账号数据（wxid_*）。\n请点右上角「数据目录」重新选择 xwechat_files 或 wxid_ 账号文件夹。");

            // 兜底：内存路径和默认目录都没定位到当前登录账号时，枚举本机固定盘/移动盘上的 xwechat_files
            if (active == null && !hasReferenced && !hasManual)
            {
                progress("正在全盘查找微信数据目录（可能需要一会儿）…");
                var foundRoots = SearchDrivesForXwechat(progress);
                if (foundRoots.Count > 0)
                {
                    var more = BuildAccountCandidates(mem, null, foundRoots);
                    candidates = MergeCandidates(candidates, more);
                    TryLockAccount(candidates, mem, out active, out emojiKey, out wxid);
                }
            }

            if (candidates.Count == 0)
            {
                string ver = wechatVer.Length > 0 ? "（微信版本 " + wechatVer + "）" : "";
                throw new Exception("已检测到微信正在运行" + ver + "，但没有找到账号数据目录。\n请确认：\n1. 已经登录微信（不是停在扫码界面）；\n2. 至少打开过一次聊天窗口；\n3. 可点击右上角「数据目录」手动选择 xwechat_files 或 wxid_ 账号目录；\n4. 本工具目前只支持微信 4.x。");
            }

            if (active == null)
            {
                // seed 没验证成功：按候选排序回退（手动选择 > 内存引用 > 全盘搜索 > 修改时间）
                AccountCandidate fallback = candidates[0];
                var fallbackSamples = CollectSamples(Path.Combine(fallback.Dir, "business", "emoticon"));
                if (fallbackSamples.Count == 0)
                {
                    var empty = new ScanResult();
                    empty.Account = fallback.Name;
                    empty.Notice = string.Format("已检测到微信账号 {0}，但本机还没有可导出的表情缓存。\n请先在微信里打开表情面板或使用一次表情，然后点“刷新”。", fallback.Name);
                    return empty;
                }
                string ver = wechatVer.Length > 0 ? "微信版本 " + wechatVer + "，" : "";
                throw new Exception(string.Format(
                    "已找到账号 {0} 和表情文件，但未能提取表情密钥。\n{1}请确认：\n" +
                    "1. 微信已登录（不是停在扫码界面），并稍等几秒后重试；\n" +
                    "2. 如果微信是以管理员身份运行的，请右键以管理员身份运行本程序；\n" +
                    "3. 如果数据目录不在默认位置，可点右上角「数据目录」手动选择；\n" +
                    "4. 若微信刚升级过版本，可能暂不兼容，请反馈版本号。",
                    fallback.Name, ver));
            }

            string account = active.Dir;
            string emoRootFinal = Path.Combine(account, "business", "emoticon");
            string wxidDir = active.Name;
            string dbFile = Path.Combine(account, "db_storage", "emoticon", "emoticon.db");
            progress("正在解密表情数据库…");
            if (!File.Exists(dbFile))
                throw new Exception(string.Format("已检测到微信账号 {0}，但找不到表情数据库 emoticon.db。\n请先在微信里打开一次表情面板，再点“刷新”。", wxidDir));

            string tmpDir = Path.Combine(Path.GetTempPath(), "wxemoji_lite_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            string tmpDb = Path.Combine(tmpDir, "emoticon.db");
            try
            {
                try
                {
                    DecryptDatabase(dbFile, tmpDb, pids);
                }
                catch (Exception ex)
                {
                    string ver = wechatVer.Length > 0 ? "微信版本 " + wechatVer + "，" : "";
                    throw new Exception(string.Format("已定位账号 {0}，但解密表情数据库失败。\n{1}{2}", wxidDir, ver, ex.Message));
                }

                progress("正在整理表情包…");
                var store = ReadStore(emoRootFinal, emojiKey, tmpDb);
                var mine = ReadMine(emoRootFinal, emojiKey, tmpDb, store.StoreMd5s);

                progress("正在读取缩略图…");
                var thumbs = LoadThumbs(emoRootFinal, emojiKey);
                foreach (var pack in store.Packs) AssignThumbs(pack, thumbs);
                AssignThumbs(mine, thumbs);

                var result = new ScanResult();
                result.Account = wxidDir;
                foreach (var p in store.Packs) result.Packs.Add(p);
                if (mine.Items.Count > 0) result.Packs.Add(mine);
                result.MineCount = mine.Items.Count;

                progress("正在生成预览…");
                for (int i = 0; i < result.Packs.Count; i++)
                {
                    if ((i & 1) == 0) progress("正在生成预览… " + (i + 1) + "/" + result.Packs.Count);
                    result.Packs[i].GetPreview();
                }
                return result;
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        // ==================== 进程 / 内存检测 ====================

        static string WeChatVersion(List<int> pids)
        {
            foreach (int pid in pids)
            {
                try
                {
                    using (var p = Process.GetProcessById(pid))
                    {
                        string path = p.MainModule.FileName;
                        var vi = FileVersionInfo.GetVersionInfo(path);
                        if (!string.IsNullOrEmpty(vi.FileVersion)) return vi.FileVersion;
                    }
                }
                catch { }
            }
            return "";
        }

        static List<int> WeChatPids()
        {
            var list = new List<Process>();
            foreach (string name in new string[] { "Weixin", "WeChat" })
            {
                try { list.AddRange(Process.GetProcessesByName(name)); }
                catch { }
            }
            var entries = new List<KeyValuePair<long, int>>();
            foreach (var p in list)
            {
                try { entries.Add(new KeyValuePair<long, int>(p.WorkingSet64, p.Id)); }
                catch { }
                try { p.Dispose(); } catch { }
            }
            entries.Sort(delegate(KeyValuePair<long, int> a, KeyValuePair<long, int> b) { return b.Key.CompareTo(a.Key); });
            var pids = new List<int>();
            foreach (var e in entries) pids.Add(e.Value);
            return pids;
        }

        class SeedMemory
        {
            public HashSet<string> Seeds = new HashSet<string>();
            public Dictionary<string, int> AccountRefs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public bool AnyAccess;
            public bool ReadAny;
        }

        class AccountCandidate
        {
            public string Dir = "";
            public string Name = "";
            public bool Referenced;
            public bool Manual;
            public bool DiskFound;
            public int RefCount;
            public DateTime Mtime = DateTime.MinValue;
        }

        static readonly Regex PathRegex = new Regex(
            @"([A-Za-z]:\\[^""<>|?*\x00-\x1F]{0,300}?\\xwechat_files)(?:\\(wxid_[A-Za-z0-9_]+))?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // 不依赖 xwechat_files 目录名：直接从 ...\wxid_xxx\db_storage 或 ...\wxid_xxx\business\emoticon 反推账号目录
        static readonly Regex AccountPathRegex = new Regex(
            @"([A-Za-z]:\\[^""<>|?*\x00-\x1F]{0,300}?\\wxid_[A-Za-z0-9_]+)\\(?:db_storage|business\\emoticon)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static SeedMemory ScanPrimaryMemory(List<int> pids)
        {
            var info = new SeedMemory();
            bool pathDone = false;
            foreach (int pid in pids)
            {
                IntPtr h = Native.OpenProcess(0x0410, false, pid);
                if (h == IntPtr.Zero) continue;
                info.AnyAccess = true;
                bool readAny = false;
                try
                {
                    foreach (ulong[] reg in Native.Regions(h))
                    {
                        ulong off = 0;
                        byte[] tail = null;
                        while (off < reg[1])
                        {
                            int cur = (int)Math.Min((ulong)Chunk, reg[1] - off);
                            byte[] chunk = Native.Read(h, reg[0] + off, cur);
                            if (chunk != null)
                            {
                                readAny = true;
                                info.ReadAny = true;
                                byte[] data;
                                if (tail == null) data = chunk;
                                else
                                {
                                    data = new byte[tail.Length + chunk.Length];
                                    Buffer.BlockCopy(tail, 0, data, 0, tail.Length);
                                    Buffer.BlockCopy(chunk, 0, data, tail.Length, chunk.Length);
                                }
                                ExtractSeeds(data, info.Seeds);
                                if (!pathDone) ExtractPaths(data, info);
                                int keep = Math.Min(2048, data.Length);
                                tail = new byte[keep];
                                Buffer.BlockCopy(data, data.Length - keep, tail, 0, keep);
                            }
                            else tail = null;
                            off += (ulong)cur;
                        }
                    }
                }
                finally { Native.CloseHandle(h); }

                if (readAny && info.AccountRefs.Count > 0) pathDone = true;
                if (info.Seeds.Count > 0 && info.AccountRefs.Count > 0) break;
            }
            return info;
        }

        static void ExtractSeeds(byte[] data, HashSet<string> seeds)
        {
            int n = data.Length;
            int i = 0;
            while (i < n)
            {
                byte b = data[i];
                if (b >= (byte)'0' && b <= (byte)'9')
                {
                    if (i + 1 < n && data[i + 1] == 0)
                    {
                        // UTF-16LE 数字串
                        int start = i;
                        while (i + 1 < n && data[i] >= (byte)'0' && data[i] <= (byte)'9' && data[i + 1] == 0) i += 2;
                        int len = (i - start) / 2;
                        if (len >= 9 && len <= 10)
                        {
                            string t = Encoding.Unicode.GetString(data, start, i - start);
                            long v;
                            if (long.TryParse(t, out v) && v >= 100000000L && v <= 4000000000L) seeds.Add(t);
                        }
                    }
                    else
                    {
                        // ASCII 数字串（只接受完整数字串，避免把长数字里的片段当候选）
                        int start = i;
                        while (i < n && data[i] >= (byte)'0' && data[i] <= (byte)'9') i++;
                        int len = i - start;
                        if (len >= 9 && len <= 10)
                        {
                            string t = Encoding.ASCII.GetString(data, start, len);
                            long v;
                            if (long.TryParse(t, out v) && v >= 100000000L && v <= 4000000000L) seeds.Add(t);
                        }
                    }
                }
                else i++;
            }
        }

        static readonly byte[] AsciiNeedle = Encoding.ASCII.GetBytes("xwechat_files");
        static readonly byte[] WideNeedle = Encoding.Unicode.GetBytes("xwechat_files");
        static readonly byte[] AsciiDbNeedle = Encoding.ASCII.GetBytes("db_storage");
        static readonly byte[] WideDbNeedle = Encoding.Unicode.GetBytes("db_storage");
        static readonly byte[] AsciiBizNeedle = Encoding.ASCII.GetBytes("business\\emoticon");
        static readonly byte[] WideBizNeedle = Encoding.Unicode.GetBytes("business\\emoticon");

        static bool MatchAt(byte[] data, int pos, byte[] needle)
        {
            if (pos < 0 || pos + needle.Length > data.Length) return false;
            for (int k = 0; k < needle.Length; k++) if (data[pos + k] != needle[k]) return false;
            return true;
        }

        static bool IsPathByte(byte b)
        {
            if (b < 0x20 || b == 0x7F) return false;
            return b != (byte)'<' && b != (byte)'>' && b != (byte)'"' && b != (byte)'|' && b != (byte)'?' && b != (byte)'*';
        }

        static bool IsPathChar(char c)
        {
            if (c < 0x20 || c == 0x7F) return false;
            return c != '<' && c != '>' && c != '"' && c != '|' && c != '?' && c != '*';
        }

        static void ExtractPaths(byte[] data, SeedMemory info)
        {
            int n = data.Length;
            for (int i = 0; i < n; i++)
            {
                byte b = data[i];
                if (b == (byte)'x' || b == (byte)'X')
                {
                    if (MatchAt(data, i, AsciiNeedle)) ExtractSegmentAt(data, i, AsciiNeedle.Length, false, info);
                    else if (MatchAt(data, i, WideNeedle)) ExtractSegmentAt(data, i, WideNeedle.Length, true, info);
                }
                else if (b == (byte)'d' || b == (byte)'D')
                {
                    if (MatchAt(data, i, AsciiDbNeedle)) ExtractSegmentAt(data, i, AsciiDbNeedle.Length, false, info);
                    else if (MatchAt(data, i, WideDbNeedle)) ExtractSegmentAt(data, i, WideDbNeedle.Length, true, info);
                }
                else if (b == (byte)'b' || b == (byte)'B')
                {
                    if (MatchAt(data, i, AsciiBizNeedle)) ExtractSegmentAt(data, i, AsciiBizNeedle.Length, false, info);
                    else if (MatchAt(data, i, WideBizNeedle)) ExtractSegmentAt(data, i, WideBizNeedle.Length, true, info);
                }
            }
        }

        static void ExtractSegmentAt(byte[] data, int i, int needleLen, bool wide, SeedMemory info)
        {
            int n = data.Length;
            if (!wide)
            {
                // 只取与 needle 连续的可打印路径片段，避免把相邻的两段内存拼成假路径
                int lo = i;
                while (lo > 0 && i - lo < 700 && IsPathByte(data[lo - 1])) lo--;
                int hi = i + needleLen;
                while (hi < n && hi - i < 900 && IsPathByte(data[hi])) hi++;
                int start = lo;
                for (int p = i - 3; p >= lo; p--)
                {
                    byte c0 = data[p], c1 = data[p + 1], c2 = data[p + 2];
                    if (((c0 >= (byte)'A' && c0 <= (byte)'Z') || (c0 >= (byte)'a' && c0 <= (byte)'z')) && c1 == (byte)':' && c2 == (byte)'\\')
                    {
                        start = p;
                        break;
                    }
                }
                string s = Encoding.Default.GetString(data, start, hi - start);
                CheckPathString(s, info);
            }
            else
            {
                int lo = i;
                while (lo >= 2 && i - lo < 1400)
                {
                    char c = (char)(data[lo - 2] | (data[lo - 1] << 8));
                    if (!IsPathChar(c)) break;
                    lo -= 2;
                }
                int hi = i + needleLen;
                while (hi + 1 < n && hi - i < 1800)
                {
                    char c = (char)(data[hi] | (data[hi + 1] << 8));
                    if (!IsPathChar(c)) break;
                    hi += 2;
                }
                string s = Encoding.Unicode.GetString(data, lo, hi - lo);
                CheckPathString(s, info);
            }
        }

        static void CheckPathString(string s, SeedMemory info)
        {
            try
            {
                foreach (Match m in PathRegex.Matches(s))
                {
                    string root = TrimDirPath(m.Groups[1].Value);
                    if (root.Length == 0) continue;
                    info.Roots.Add(root);
                    if (m.Groups[2].Success)
                    {
                        string acc = TrimDirPath(root + "\\" + m.Groups[2].Value);
                        int n;
                        info.AccountRefs.TryGetValue(acc, out n);
                        info.AccountRefs[acc] = n + 1;
                    }
                }
                foreach (Match m in AccountPathRegex.Matches(s))
                {
                    string acc = TrimDirPath(m.Groups[1].Value);
                    if (acc.Length == 0) continue;
                    int n;
                    info.AccountRefs.TryGetValue(acc, out n);
                    info.AccountRefs[acc] = n + 1;
                    try
                    {
                        string parent = TrimDirPath(Path.GetDirectoryName(acc));
                        if (parent.Length > 0) info.Roots.Add(parent);
                    }
                    catch { }
                }
            }
            catch { }
        }

        static string TrimDirPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            p = p.Replace('/', '\\');
            if (p.Length > 3) p = p.TrimEnd('\\');
            return p;
        }

        static string NormalizeDirPath(string p)
        {
            p = Path.GetFullPath(p.Trim());
            if (p.Length > 3) p = p.TrimEnd('\\');
            return p;
        }

        static bool LooksLikeAccountDir(string dir)
        {
            if (!Directory.Exists(dir)) return false;
            // 微信 4.x 账号目录特征（3.x 的 FileStorage/Msg 不算）
            if (Directory.Exists(Path.Combine(dir, "db_storage"))) return true;
            if (Directory.Exists(Path.Combine(dir, "business"))) return true;
            if (Directory.Exists(Path.Combine(dir, "msg"))) return true;
            return false;
        }

        static DateTime AccountMtime(string dir)
        {
            DateTime best = DateTime.MinValue;
            try
            {
                string db = Path.Combine(dir, "db_storage", "emoticon", "emoticon.db");
                if (File.Exists(db)) best = File.GetLastWriteTime(db);
                string dbDir = Path.Combine(dir, "db_storage");
                if (best == DateTime.MinValue && Directory.Exists(dbDir))
                    best = Directory.GetLastWriteTime(dbDir);
            }
            catch { }
            return best;
        }

        static void AddIfNew(List<string> list, string p)
        {
            if (!list.Contains(p)) list.Add(p);
        }

        static void AddAccountDirs(string dir, List<string> res)
        {
            try
            {
                foreach (string d in Directory.GetDirectories(dir, "wxid_*"))
                {
                    if (LooksLikeAccountDir(d)) AddIfNew(res, NormalizeDirPath(d));
                }
            }
            catch { }
        }

        // 用户手动选择的路径：可以是 xwechat_files 目录、wxid_ 账号目录，或它们的上一级目录
        public static List<string> ResolveManualAccounts(string path)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(path)) return res;
            try
            {
                string p = NormalizeDirPath(path.Trim().Trim('"'));
                if (!Directory.Exists(p)) return res;
                string name = Path.GetFileName(p);
                if (name.StartsWith("wxid_", StringComparison.OrdinalIgnoreCase) && LooksLikeAccountDir(p))
                    AddIfNew(res, p);
                AddAccountDirs(p, res);
                try
                {
                    string xwf = Path.Combine(p, "xwechat_files");
                    if (Directory.Exists(xwf)) AddAccountDirs(xwf, res);
                }
                catch { }
            }
            catch { }
            return res;
        }

        static void AddAccountsUnderRoots(List<string> roots, bool manual, bool disk, Action<string, bool, int, bool, bool> add)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in roots)
            {
                string nr;
                try { nr = NormalizeDirPath(root); }
                catch { continue; }
                if (!seen.Add(nr)) continue;
                if (!Directory.Exists(nr)) continue;
                try
                {
                    foreach (string dir in Directory.GetDirectories(nr, "wxid_*"))
                        add(dir, false, 0, manual, disk);
                }
                catch { }
            }
        }

        static void SortCandidates(List<AccountCandidate> list)
        {
            list.Sort(delegate(AccountCandidate a, AccountCandidate b)
            {
                // 用户手动指定的目录优先级最高，其次才是进程内存引用的当前账号
                if (a.Manual != b.Manual) return a.Manual ? -1 : 1;
                if (a.Referenced != b.Referenced) return a.Referenced ? -1 : 1;
                if (a.DiskFound != b.DiskFound) return a.DiskFound ? -1 : 1;
                int c = b.RefCount.CompareTo(a.RefCount);
                if (c != 0) return c;
                c = b.Mtime.CompareTo(a.Mtime);
                if (c != 0) return c;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
        }

        static List<AccountCandidate> BuildAccountCandidates(SeedMemory mem, string manualPath, List<string> extraRoots)
        {
            var map = new Dictionary<string, AccountCandidate>(StringComparer.OrdinalIgnoreCase);

            Action<string, bool, int, bool, bool> add = delegate(string dir, bool referenced, int refCount, bool manual, bool disk)
            {
                try
                {
                    if (!LooksLikeAccountDir(dir)) return;
                    string full = NormalizeDirPath(dir);
                    AccountCandidate c;
                    if (!map.TryGetValue(full, out c))
                    {
                        c = new AccountCandidate();
                        c.Dir = full;
                        c.Name = Path.GetFileName(full);
                        c.Mtime = AccountMtime(full);
                        map[full] = c;
                    }
                    if (referenced)
                    {
                        c.Referenced = true;
                        if (refCount > c.RefCount) c.RefCount = refCount;
                    }
                    if (manual) c.Manual = true;
                    if (disk) c.DiskFound = true;
                }
                catch { }
            };

            // 1) 用户手动指定的数据目录
            foreach (string dir in ResolveManualAccounts(manualPath)) add(dir, false, 0, true, false);

            // 2) 微信进程内存里出现过的账号目录与根目录
            foreach (var kv in mem.AccountRefs) add(kv.Key, true, kv.Value, false, false);
            var roots = new List<string>();
            foreach (var r in mem.Roots) roots.Add(r);
            // 3) 默认目录
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            roots.Add(Path.Combine(docs, "xwechat_files"));
            AddAccountsUnderRoots(roots, false, false, add);
            // 4) 全盘搜索找到的 xwechat_files 目录
            if (extraRoots != null) AddAccountsUnderRoots(extraRoots, false, true, add);

            var list = new List<AccountCandidate>(map.Values);
            SortCandidates(list);
            return list;
        }

        static void TryLockAccount(List<AccountCandidate> candidates, SeedMemory mem, out AccountCandidate active, out byte[] emojiKey, out string wxid)
        {
            active = null;
            emojiKey = null;
            wxid = null;
            foreach (var cand in candidates)
            {
                string emoRoot = Path.Combine(cand.Dir, "business", "emoticon");
                var samples = CollectSamples(emoRoot);
                if (samples.Count == 0) continue;
                foreach (string variant in WxidVariants(cand.Name))
                {
                    byte[] key = FindEmojiKeyFromSeeds(mem.Seeds, samples, variant);
                    if (key != null)
                    {
                        active = cand;
                        emojiKey = key;
                        wxid = variant;
                        return;
                    }
                }
            }
        }

        static List<AccountCandidate> MergeCandidates(List<AccountCandidate> a, List<AccountCandidate> b)
        {
            var map = new Dictionary<string, AccountCandidate>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in a) map[c.Dir] = c;
            foreach (var c in b)
            {
                AccountCandidate old;
                if (map.TryGetValue(c.Dir, out old))
                {
                    if (c.Manual) old.Manual = true;
                    if (c.DiskFound) old.DiskFound = true;
                    if (c.Referenced)
                    {
                        old.Referenced = true;
                        if (c.RefCount > old.RefCount) old.RefCount = c.RefCount;
                    }
                    if (c.Mtime > old.Mtime) old.Mtime = c.Mtime;
                }
                else map[c.Dir] = c;
            }
            var list = new List<AccountCandidate>(map.Values);
            SortCandidates(list);
            return list;
        }

        // ==================== 全盘兜底搜索 ====================

        static readonly string[] SkipDirNames = new string[]
        {
            "Windows", "Program Files", "Program Files (x86)", "ProgramData",
            "$Recycle.Bin", "System Volume Information", "Recovery", "PerfLogs",
            "MSOCache", "Config.Msi", "AppData", "node_modules", ".git", ".svn",
            "Windows.old", "OneDriveTemp", "$WinREAgent", "$SysReset"
        };

        static bool IsSkipDirName(string name)
        {
            foreach (string s in SkipDirNames)
                if (string.Equals(name, s, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static bool HasWxidAccountDir(string dir)
        {
            try
            {
                foreach (string d in Directory.GetDirectories(dir, "wxid_*"))
                    if (LooksLikeAccountDir(d)) return true;
            }
            catch { }
            return false;
        }

        static void ScanXwechatTree(string startDir, int maxDepth, int budgetMs, int maxDirs, List<string> roots,
            HashSet<string> seen, Action<string> progress, ref int count, Stopwatch progressSw)
        {
            // 广度优先：先找浅层常见位置；带时间/目录数预算，避免全盘扫描卡太久
            var queue = new Queue<KeyValuePair<string, int>>();
            queue.Enqueue(new KeyValuePair<string, int>(startDir, 0));
            int startCount = count;
            var sw = Stopwatch.StartNew();
            while (queue.Count > 0)
            {
                if (budgetMs > 0 && sw.ElapsedMilliseconds > budgetMs) break;
                if (maxDirs > 0 && count - startCount >= maxDirs) break;
                KeyValuePair<string, int> cur = queue.Dequeue();
                string dir = cur.Key;
                int depth = cur.Value;
                count++;
                try
                {
                    string name = "";
                    try { name = Path.GetFileName(dir.TrimEnd('\\')); } catch { }
                    if (name.Equals("xwechat_files", StringComparison.OrdinalIgnoreCase))
                    {
                        if (HasWxidAccountDir(dir))
                        {
                            string nd = NormalizeDirPath(dir);
                            if (seen.Add(nd)) roots.Add(nd);
                        }
                        continue; // 找到后不再深入
                    }
                    if (depth > 0)
                    {
                        if (IsSkipDirName(name)) continue;
                        try
                        {
                            FileAttributes attr = File.GetAttributes(dir);
                            if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                        }
                        catch { continue; }
                    }
                    if (depth >= maxDepth) continue;
                    string[] subs;
                    try { subs = Directory.GetDirectories(dir); }
                    catch { continue; }
                    foreach (string sub in subs)
                    {
                        string nm = "";
                        try { nm = Path.GetFileName(sub); } catch { }
                        if (IsSkipDirName(nm)) continue;
                        queue.Enqueue(new KeyValuePair<string, int>(sub, depth + 1));
                    }
                }
                catch { }
                if (progress != null && (count & 0x3FF) == 0 && progressSw.ElapsedMilliseconds > 900)
                {
                    progress("正在全盘查找微信数据目录… 已检查 " + count + " 个文件夹");
                    progressSw.Restart();
                }
            }
        }

        static List<string> SearchDrivesForXwechat(Action<string> progress)
        {
            var roots = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch { return roots; }
            int count = 0;
            var sw = Stopwatch.StartNew();
            string sysRoot = "";
            try { sysRoot = Path.GetPathRoot(Environment.SystemDirectory); } catch { }
            foreach (DriveInfo d in drives)
            {
                bool ready = false;
                DriveType dt = DriveType.Unknown;
                string rootPath = "";
                try
                {
                    ready = d.IsReady;
                    dt = d.DriveType;
                    rootPath = d.RootDirectory.FullName;
                }
                catch { }
                if (!ready) continue;
                if (dt != DriveType.Fixed && dt != DriveType.Removable) continue;
                bool isSystem = string.Equals(TrimDirPath(rootPath), TrimDirPath(sysRoot), StringComparison.OrdinalIgnoreCase);
                // 系统盘只做浅层扫描（默认文档目录已经单独覆盖），数据盘/移动盘深一点；都带时间预算
                int maxDepth = isSystem ? 4 : (dt == DriveType.Removable ? 6 : 9);
                int budgetMs = isSystem ? 7000 : (dt == DriveType.Removable ? 12000 : 20000);
                int maxDirs = isSystem ? 60000 : 250000;
                if (progress != null) progress("正在全盘查找微信数据目录… " + rootPath);
                ScanXwechatTree(rootPath, maxDepth, budgetMs, maxDirs, roots, seen, progress, ref count, sw);
            }
            return roots;
        }

        static List<string> FindXwechatRoots(string startDir, int maxDepth)
        {
            var roots = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int count = 0;
            var sw = Stopwatch.StartNew();
            ScanXwechatTree(startDir, maxDepth, 0, 0, roots, seen, null, ref count, sw);
            return roots;
        }

        static List<byte[]> CollectSamples(string emoRoot)
        {
            var files = new List<string>();
            foreach (string sub in new string[] { "PersistStore", "Persist", "Thumb", "ThumbStore" })
            {
                string d = Path.Combine(emoRoot, sub);
                if (!Directory.Exists(d)) continue;
                try { files.AddRange(Directory.GetFiles(d, "*", SearchOption.AllDirectories)); }
                catch { }
            }
            var candidates = new List<KeyValuePair<long, string>>();
            foreach (string f in files)
            {
                try
                {
                    if (f.EndsWith(".icon", StringComparison.OrdinalIgnoreCase)) continue;
                    var fi = new FileInfo(f);
                    if (fi.Length < 64) continue;
                    candidates.Add(new KeyValuePair<long, string>(fi.Length, f));
                }
                catch { }
            }
            candidates.Sort(delegate(KeyValuePair<long, string> a, KeyValuePair<long, string> b) { return a.Key.CompareTo(b.Key); });
            var samples = new List<byte[]>();
            foreach (var kv in candidates)
            {
                try
                {
                    samples.Add(File.ReadAllBytes(kv.Value));
                    if (samples.Count >= 6) break;
                }
                catch { }
            }
            return samples;
        }

        static byte[] FindEmojiKeyFromSeeds(IEnumerable<string> seeds, List<byte[]> samples, string wxid)
        {
            if (samples.Count == 0) return null;
            int need = Math.Min(2, samples.Count);
            foreach (string seed in seeds)
            {
                byte[] key = DeriveEmojiKey(seed, wxid);
                int hits = 0;
                foreach (byte[] s in samples)
                {
                    if (FirstBlockOk(s, key))
                    {
                        hits++;
                        if (hits >= need) return key;
                    }
                }
            }
            return null;
        }

        static string[] WxidVariants(string dir)
        {
            var list = new List<string>();
            var set = new HashSet<string>(StringComparer.Ordinal);
            Action<string> add = delegate(string s)
            {
                if (!string.IsNullOrEmpty(s) && set.Add(s)) list.Add(s);
            };
            // 常见形式：目录名去掉末尾 _xxxx 就是密钥里使用的 wxid
            add(System.Text.RegularExpressions.Regex.Replace(dir, "_[0-9a-fA-F]{4}$", ""));
            add(System.Text.RegularExpressions.Regex.Replace(dir, "_[0-9A-Za-z]{2,8}$", ""));
            add(dir);
            return list.ToArray();
        }

        static byte[] DeriveEmojiKey(string seed, string wxid)
        {
            using (var md5 = MD5.Create())
                return md5.ComputeHash(Encoding.UTF8.GetBytes(seed + wxid + "EMOTICON"));
        }

        static bool FirstBlockOk(byte[] data, byte[] key)
        {
            if (data.Length < 16) return false;
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.None;
                    aes.Key = key;
                    aes.IV = key;
                    byte[] head = new byte[16];
                    Buffer.BlockCopy(data, 0, head, 0, 16);
                    byte[] plain = aes.CreateDecryptor().TransformFinalBlock(head, 0, 16);
                    return Magic(plain);
                }
            }
            catch { return false; }
        }

        static bool Magic(byte[] b)
        {
            if (b.Length < 4) return false;
            if (b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return true;
            if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return true;
            if (b[0] == 0xFF && b[1] == 0xD8) return true;
            if (b[0] == 'w' && b[1] == 'x' && b[2] == 'g' && b[3] == 'f') return true;
            if (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F') return true;
            return false;
        }

        // ---------- 数据库 ----------

        static void DecryptDatabase(string src, string dst, List<int> pids)
        {
            byte[] page1 = new byte[PageSize];
            using (var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                ReadFull(fs, page1, PageSize);
            }
            byte[] key = null;
            foreach (int pid in pids)
            {
                key = ScanDbKey(pid, page1);
                if (key != null) break;
            }
            if (key == null) throw new Exception("未能提取数据库密钥。\n请稍等几秒后点“刷新”（微信密钥会随登录刷新）。");

            long size = new FileInfo(src).Length;
            long total = (size + PageSize - 1) / PageSize;
            using (var fin = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var fout = File.Create(dst))
            {
                byte[] page = new byte[PageSize];
                for (long pg = 1; pg <= total; pg++)
                {
                    int n = ReadFull(fin, page, PageSize);
                    if (n == 0) break;
                    if (n < PageSize) Array.Clear(page, n, PageSize - n);
                    byte[] plain = DecryptPage(key, page, pg);
                    fout.Write(plain, 0, plain.Length);
                }
            }
        }

        static byte[] DecryptPage(byte[] key, byte[] page, long pgno)
        {
            byte[] iv = new byte[16];
            Buffer.BlockCopy(page, PageSize - Reserve, iv, 0, 16);
            using (var aes = Aes.Create())
            {
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.None;
                aes.Key = key;
                aes.IV = iv;
                var dec = aes.CreateDecryptor();
                if (pgno == 1)
                {
                    byte[] body = new byte[PageSize - SaltSize - Reserve];
                    Buffer.BlockCopy(page, SaltSize, body, 0, body.Length);
                    byte[] plain = dec.TransformFinalBlock(body, 0, body.Length);
                    byte[] outb = new byte[PageSize];
                    byte[] hdr = Encoding.ASCII.GetBytes("SQLite format 3\0");
                    Buffer.BlockCopy(hdr, 0, outb, 0, 16);
                    Buffer.BlockCopy(plain, 0, outb, 16, plain.Length);
                    return outb;
                }
                else
                {
                    byte[] body = new byte[PageSize - Reserve];
                    Buffer.BlockCopy(page, 0, body, 0, body.Length);
                    byte[] plain = dec.TransformFinalBlock(body, 0, body.Length);
                    byte[] outb = new byte[PageSize];
                    Buffer.BlockCopy(plain, 0, outb, 0, plain.Length);
                    return outb;
                }
            }
        }

        static byte[] ScanDbKey(int pid, byte[] page1)
        {
            IntPtr h = Native.OpenProcess(0x0410, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var regions = Native.Regions(h);
                var needles = new HashSet<ulong>();
                foreach (ulong[] reg in regions)
                {
                    ulong off = 0;
                    byte[] tail = null;
                    ulong tailBase = reg[0];
                    while (off < reg[1])
                    {
                        int cur = (int)Math.Min((ulong)Chunk, reg[1] - off);
                        byte[] chunk = Native.Read(h, reg[0] + off, cur);
                        if (chunk != null)
                        {
                            byte[] data = tail == null ? chunk : Concat(tail, chunk);
                            ulong dbase = tail == null ? reg[0] + off : tailBase;
                            int pos = IndexOf(data, CipherName, 0);
                            while (pos >= 0)
                            {
                                needles.Add(dbase + (ulong)pos);
                                pos = IndexOf(data, CipherName, pos + 1);
                            }
                            int keep = Math.Min(32, data.Length);
                            tail = Slice(data, data.Length - keep, keep);
                            tailBase = dbase + (ulong)(data.Length - keep);
                        }
                        else { tail = null; tailBase = reg[0] + off + (ulong)cur; }
                        off += (ulong)cur;
                    }
                }
                if (needles.Count == 0) return null;

                var patterns = new List<byte[]>();
                foreach (ulong a in needles)
                {
                    byte[] p = new byte[16];
                    Buffer.BlockCopy(BitConverter.GetBytes(a), 0, p, 0, 8);
                    Buffer.BlockCopy(BitConverter.GetBytes((ulong)CipherName.Length), 0, p, 8, 8);
                    patterns.Add(p);
                }

                var seen = new HashSet<string>();
                foreach (ulong[] reg in regions)
                {
                    ulong off = 0;
                    byte[] tail = null;
                    ulong tailBase = reg[0];
                    while (off < reg[1])
                    {
                        int cur = (int)Math.Min((ulong)Chunk, reg[1] - off);
                        byte[] chunk = Native.Read(h, reg[0] + off, cur);
                        if (chunk != null)
                        {
                            byte[] data = tail == null ? chunk : Concat(tail, chunk);
                            ulong dbase = tail == null ? reg[0] + off : tailBase;
                            foreach (byte[] pat in patterns)
                            {
                                int pos = IndexOf(data, pat, 0);
                                while (pos >= 0)
                                {
                                    ulong qaddr = dbase + (ulong)pos;
                                    if (qaddr > 0x20)
                                    {
                                        byte[] node = Native.Read(h, qaddr - 0x10, 0x50);
                                        if (node != null && node.Length >= 0x40)
                                        {
                                            ulong n1 = BitConverter.ToUInt64(node, 0x10);
                                            ulong n2 = BitConverter.ToUInt64(node, 0x18);
                                            if (n1 == 0) n1 = 0;
                                            if (n2 == (ulong)CipherName.Length)
                                            {
                                                ulong cfg = BitConverter.ToUInt64(node, 0x28);
                                                if (cfg >= 0x10000 && cfg < MaxAddr)
                                                {
                                                    byte[] obj = Native.Read(h, cfg + 0x88, 0x28);
                                                    if (obj != null && obj.Length >= 0x18)
                                                    {
                                                        ulong dp = BitConverter.ToUInt64(obj, 0x8);
                                                        ulong dl = BitConverter.ToUInt64(obj, 0x10);
                                                        if (dl > 0 && dl <= BlobMax && dp >= 0x10000 && dp < MaxAddr)
                                                        {
                                                            byte[] blob = Native.Read(h, dp, (int)dl);
                                                            if (blob != null && blob.Length == (int)dl)
                                                            {
                                                                byte[] decoded = new byte[blob.Length];
                                                                for (int i = 0; i < blob.Length; i++) decoded[i] = (byte)(blob[i] ^ XorMask[i % XorMask.Length]);
                                                                byte[] key = ExtractCipherKey(decoded, page1);
                                                                if (key != null) return key;
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                    pos = IndexOf(data, pat, pos + 1);
                                }
                                if (patterns.Count == 0) break;
                            }
                            int keep = Math.Min(128, data.Length);
                            tail = Slice(data, data.Length - keep, keep);
                            tailBase = dbase + (ulong)(data.Length - keep);
                        }
                        else { tail = null; tailBase = reg[0] + off + (ulong)cur; }
                        off += (ulong)cur;
                    }
                }
                return null;
            }
            finally { Native.CloseHandle(h); }
        }

        static byte[] ExtractCipherKey(byte[] data, byte[] page1)
        {
            for (int i = 0; i + 1 < data.Length; i++)
            {
                if ((data[i] != 'x' && data[i] != 'X') || data[i + 1] != 0x27) continue;
                int j = i + 2;
                while (j < data.Length && IsHex(data[j])) j++;
                int len = j - (i + 2);
                if (len < 64 || len > 192 || j >= data.Length || data[j] != 0x27) continue;
                string run = Encoding.ASCII.GetString(data, i + 2, len).ToLowerInvariant();
                var starts = new List<int>();
                starts.Add(0);
                if (len > 96) for (int s = 0; s + 64 <= len; s += 32) starts.Add(s);
                foreach (int st in starts)
                {
                    if (st + 64 > len) continue;
                    byte[] key = Hex(run.Substring(st, 64));
                    int distinct = CountDistinct(key);
                    if (distinct < 15) continue;
                    if (VerifyDbKey(key, page1)) return key;
                }
            }
            return null;
        }

        static bool VerifyDbKey(byte[] encKey, byte[] page1)
        {
            byte[] salt = new byte[16];
            Buffer.BlockCopy(page1, 0, salt, 0, 16);
            byte[] macSalt = new byte[16];
            for (int i = 0; i < 16; i++) macSalt[i] = (byte)(salt[i] ^ 0x3A);
            using (var kdf = new Rfc2898DeriveBytes(encKey, macSalt, 2, HashAlgorithmName.SHA512))
            {
                byte[] macKey = kdf.GetBytes(32);
                using (var hmac = new HMACSHA512(macKey))
                {
                    byte[] data = new byte[PageSize - Reserve + 16 - 16];
                    Buffer.BlockCopy(page1, 16, data, 0, data.Length);
                    hmac.TransformBlock(data, 0, data.Length, null, 0);
                    hmac.TransformFinalBlock(BitConverter.GetBytes(1), 0, 4);
                    byte[] stored = new byte[64];
                    Buffer.BlockCopy(page1, PageSize - 64, stored, 0, 64);
                    return SlowEquals(hmac.Hash, stored);
                }
            }
        }

        // ---------- 表情包 ----------

        class StoreResult
        {
            public List<EmojiPack> Packs = new List<EmojiPack>();
            public HashSet<string> StoreMd5s = new HashSet<string>();
        }

        static StoreResult ReadStore(string emoRoot, byte[] key, string dbPath)
        {
            var result = new StoreResult();
            var blobs = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            string storeDir = Path.Combine(emoRoot, "PersistStore");
            if (Directory.Exists(storeDir))
            {
                foreach (string f in Directory.GetFiles(storeDir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        byte[] dec = DecryptEmojiFile(f, key);
                        foreach (byte[] part in SplitContainer(dec))
                        {
                            string md5 = Md5(part);
                            if (!blobs.ContainsKey(md5)) blobs[md5] = part;
                        }
                    }
                    catch { }
                }
            }

            var persist = PersistFiles(emoRoot);

            var packages = new List<string[]>();
            var captions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var files = new Dictionary<string, List<string[]>>();
            var order = new Dictionary<string, long>();

            using (var db = new SqliteDb(dbPath))
            {
                foreach (object[] r in db.Query("SELECT package_id_, package_name_ FROM kStoreEmoticonPackageTable", 2))
                    packages.Add(new string[] { Str(r[0]), Str(r[1]) });

                foreach (object[] r in db.Query("SELECT package_id_, md5_, caption_ FROM kStoreEmoticonCaptionsTable", 3))
                {
                    string k = Str(r[0]) + "|" + Str(r[1]);
                    if (!captions.ContainsKey(k)) captions[k] = Str(r[2]);
                }

                foreach (object[] r in db.Query("SELECT package_id_, md5_, sort_order_ FROM kStoreEmoticonFilesTable", 3))
                {
                    string pid = Str(r[0]);
                    if (!files.ContainsKey(pid)) files[pid] = new List<string[]>();
                    files[pid].Add(new string[] { Str(r[1]), Str(r[2]) });
                }
            }

            foreach (string[] pkg in packages)
            {
                string pid = pkg[0];
                string name = pkg[1];
                if (string.IsNullOrEmpty(name)) name = pid;
                List<string[]> rows;
                if (!files.TryGetValue(pid, out rows)) continue;
                rows.Sort(delegate(string[] a, string[] b) { return IntVal(a[1]).CompareTo(IntVal(b[1])); });

                var pack = new EmojiPack();
                pack.Name = name;
                pack.IsMine = false;
                foreach (string[] row in rows)
                {
                    string md5 = row[0];
                    byte[] data;
                    if (!blobs.TryGetValue(md5, out data))
                    {
                        string path;
                        if (persist.TryGetValue(md5, out path)) { try { data = DecryptEmojiFile(path, key); } catch { data = null; } }
                    }
                    if (data == null) continue;
                    string cap;
                    captions.TryGetValue(pid + "|" + md5, out cap);
                    var item = new EmojiItem();
                    item.Md5 = md5;
                    item.Caption = cap ?? "";
                    item.Sort = IntVal(row[1]);
                    item.Data = data;
                    pack.Items.Add(item);
                    result.StoreMd5s.Add(md5);
                }
                if (pack.Items.Count > 0)
                {
                    pack.Subtitle = pack.Items.Count + " 个表情 · 合集";
                    pack.Order = PackageStamp(pid);
                    result.Packs.Add(pack);
                }
            }

            // 新的包排在前面
            result.Packs.Sort(delegate(EmojiPack a, EmojiPack b)
            {
                return b.Order.CompareTo(a.Order);
            });
            return result;
        }

        static long PackageStamp(string packageId)
        {
            var m = System.Text.RegularExpressions.Regex.Match(packageId, @"stiker_(\d{10})");
            if (m.Success)
            {
                long stamp;
                if (long.TryParse(m.Groups[1].Value, out stamp)) return stamp;
            }
            long h = 0;
            foreach (char c in packageId) h = h * 131 + c;
            return h;
        }

        static EmojiPack ReadMine(string emoRoot, byte[] key, string dbPath, HashSet<string> storeMd5s)
        {
            var pack = new EmojiPack();
            pack.Name = "我的表情";
            pack.IsMine = true;

            var persist = PersistFiles(emoRoot);
            var order = new List<string>();
            using (var db = new SqliteDb(dbPath))
            {
                foreach (object[] r in db.Query("SELECT md5 FROM kFavEmoticonOrderTable", 1))
                {
                    string md5 = Str(r[0]);
                    if (!string.IsNullOrEmpty(md5) && !order.Contains(md5)) order.Add(md5);
                }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string md5 in order)
            {
                string path;
                if (!persist.TryGetValue(md5, out path)) continue;
                if (storeMd5s.Contains(md5)) continue;
                byte[] data;
                try { data = DecryptEmojiFile(path, key); } catch { continue; }
                var item = new EmojiItem();
                item.Md5 = md5;
                item.Caption = "";
                item.Sort = pack.Items.Count + 1;
                item.Data = data;
                pack.Items.Add(item);
                seen.Add(md5);
            }
            // 其余本地自定义表情（不重复收藏里的）
            var rest = new List<string>();
            foreach (string md5 in persist.Keys)
            {
                if (!seen.Contains(md5) && !storeMd5s.Contains(md5)) rest.Add(md5);
            }
            rest.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string md5 in rest)
            {
                byte[] data;
                try { data = DecryptEmojiFile(persist[md5], key); } catch { continue; }
                var item = new EmojiItem();
                item.Md5 = md5;
                item.Sort = pack.Items.Count + 1;
                item.Data = data;
                pack.Items.Add(item);
            }
            pack.Subtitle = pack.Items.Count + " 个表情 · 未命名";
            return pack;
        }

        static Dictionary<string, string> PersistFiles(string emoRoot)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string dir = Path.Combine(emoRoot, "Persist");
            if (!Directory.Exists(dir)) return map;
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                string md5 = Path.GetFileName(f);
                int dot = md5.IndexOf('.');
                if (dot > 0) md5 = md5.Substring(0, dot);
                if (!map.ContainsKey(md5)) map[md5] = f;
            }
            return map;
        }

        static Dictionary<string, byte[]> LoadThumbs(string emoRoot, byte[] key)
        {
            var map = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (string sub in new string[] { "Thumb", "ThumbStore" })
            {
                string dir = Path.Combine(emoRoot, sub);
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    string md5 = Path.GetFileName(f);
                    int dot = md5.IndexOf('.');
                    if (dot > 0) md5 = md5.Substring(0, dot);
                    if (map.ContainsKey(md5)) continue;
                    try
                    {
                        byte[] data = DecryptEmojiFile(f, key);
                        if (data.Length > 8 && (data[0] == 0x89 || data[0] == 0xFF || data[0] == 'G')) map[md5] = data;
                    }
                    catch { }
                }
            }
            return map;
        }

        static void AssignThumbs(EmojiPack pack, Dictionary<string, byte[]> thumbs)
        {
            foreach (var item in pack.Items)
            {
                byte[] data;
                if (thumbs.TryGetValue(item.Md5, out data)) item.PreviewData = data;
            }
        }

        static byte[] DecryptEmojiFile(string path, byte[] key)
        {
            byte[] data = File.ReadAllBytes(path);
            using (var aes = Aes.Create())
            {
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.None;
                aes.Key = key;
                aes.IV = key;
                byte[] plain;
                if (data.Length % 16 != 0)
                {
                    int len = data.Length / 16 * 16;
                    byte[] cut = new byte[len];
                    Buffer.BlockCopy(data, 0, cut, 0, len);
                    plain = aes.CreateDecryptor().TransformFinalBlock(cut, 0, cut.Length);
                }
                else plain = aes.CreateDecryptor().TransformFinalBlock(data, 0, data.Length);

                if (plain.Length > 0)
                {
                    int pad = plain[plain.Length - 1];
                    if (pad >= 1 && pad <= 16)
                    {
                        bool ok = true;
                        for (int i = plain.Length - pad; i < plain.Length; i++) if (plain[i] != pad) { ok = false; break; }
                        if (ok) Array.Resize(ref plain, plain.Length - pad);
                    }
                }
                return plain;
            }
        }

        // ---------- 容器分割 ----------

        static List<byte[]> SplitContainer(byte[] data)
        {
            var parts = new List<byte[]>();
            int i = 0, n = data.Length;
            while (i < n - 3)
            {
                string ext = MagicAt(data, i);
                if (ext == null) { i++; continue; }
                int end = ParseEnd(data, i, ext);
                if (end < 0)
                {
                    if (ext == "wxgf" || ext == "webp")
                    {
                        int next = -1;
                        for (int j = i + 4; j < n - 3; j++) if (MagicAt(data, j) != null) { next = j; break; }
                        end = next >= 0 ? next : n;
                    }
                    else { i++; continue; }
                }
                if (end - i < 16) { i++; continue; }
                byte[] part = new byte[end - i];
                Buffer.BlockCopy(data, i, part, 0, part.Length);
                parts.Add(part);
                i = end;
            }
            return parts;
        }

        static string MagicAt(byte[] d, int i)
        {
            if (i + 8 <= d.Length && d[i] == 0x89 && d[i + 1] == 0x50 && d[i + 2] == 0x4E && d[i + 3] == 0x47) return "png";
            if (i + 6 <= d.Length && d[i] == 'G' && d[i + 1] == 'I' && d[i + 2] == 'F') return "gif";
            if (i + 2 <= d.Length && d[i] == 0xFF && d[i + 1] == 0xD8) return "jpg";
            if (i + 4 <= d.Length && d[i] == 'w' && d[i + 1] == 'x' && d[i + 2] == 'g' && d[i + 3] == 'f') return "wxgf";
            if (i + 4 <= d.Length && d[i] == 'R' && d[i + 1] == 'I' && d[i + 2] == 'F' && d[i + 3] == 'F') return "webp";
            return null;
        }

        static int ParseEnd(byte[] d, int i, string ext)
        {
            if (ext == "png") return PngEnd(d, i);
            if (ext == "gif") return GifEnd(d, i);
            if (ext == "jpg") return JpegEnd(d, i);
            return -1;
        }

        static int PngEnd(byte[] d, int start)
        {
            int pos = start + 8, n = d.Length;
            while (pos + 8 <= n)
            {
                uint len = (uint)((d[pos] << 24) | (d[pos + 1] << 16) | (d[pos + 2] << 8) | d[pos + 3]);
                bool iend = d[pos + 4] == 'I' && d[pos + 5] == 'E' && d[pos + 6] == 'N' && d[pos + 7] == 'D';
                long end = (long)pos + 8 + len + 4;
                if (end > n) return -1;
                if (iend) return (int)end;
                pos = (int)end;
            }
            return -1;
        }

        static int GifEnd(byte[] d, int start)
        {
            int pos = start + 6, n = d.Length;
            if (pos + 7 > n) return -1;
            byte flags = d[pos + 4];
            pos += 7;
            if ((flags & 0x80) != 0) pos += 3 * (1 << ((flags & 0x07) + 1));
            while (pos < n)
            {
                byte b = d[pos];
                if (b == 0x3B) return pos + 1;
                if (b == 0x21) pos += 2;
                else if (b == 0x2C)
                {
                    pos += 10;
                    if (pos <= n && (d[pos - 1] & 0x80) != 0) pos += 3 * (1 << ((d[pos - 1] & 0x07) + 1));
                    if (pos >= n) return -1;
                    pos += 1;
                }
                else return -1;
                while (pos < n)
                {
                    int sz = d[pos++];
                    if (sz == 0) break;
                    pos += sz;
                }
                if (pos > n) return -1;
            }
            return -1;
        }

        static int JpegEnd(byte[] d, int start)
        {
            int pos = start + 2, n = d.Length;
            while (pos + 2 <= n)
            {
                if (d[pos] != 0xFF) { pos++; continue; }
                if (d[pos + 1] == 0x00) { pos += 2; continue; }
                int marker = d[pos + 1];
                if (marker == 0xD9) return pos + 2;
                if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) { pos += 2; continue; }
                if (pos + 4 > n) return -1;
                int seg = (d[pos + 2] << 8) | d[pos + 3];
                if (seg < 2 || pos + 2 + seg > n) return -1;
                pos += 2 + seg;
            }
            return -1;
        }

        // ---------- 工具 ----------

        public static string Sanitize(string name)
        {
            if (name == null) return "";
            var sb = new StringBuilder();
            foreach (char c in name)
            {
                if ("\\/:*?\"<>|".IndexOf(c) >= 0 || c < 32) sb.Append('_');
                else sb.Append(c);
            }
            string s = sb.ToString().Trim().Trim('.');
            return s.Length == 0 ? "未命名" : s;
        }

        static string Str(object o) { return o == null ? "" : o.ToString(); }

        static int IntVal(string s)
        {
            int n;
            return int.TryParse(s, out n) ? n : 0;
        }

        static int CountDistinct(byte[] b)
        {
            var set = new HashSet<byte>();
            foreach (byte x in b) set.Add(x);
            return set.Count;
        }

        static bool IsHex(byte b)
        {
            return (b >= '0' && b <= '9') || (b >= 'a' && b <= 'f') || (b >= 'A' && b <= 'F');
        }

        static byte[] Hex(string s)
        {
            byte[] b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
            return b;
        }

        static byte[] Concat(byte[] a, byte[] b)
        {
            byte[] r = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, r, 0, a.Length);
            Buffer.BlockCopy(b, 0, r, a.Length, b.Length);
            return r;
        }

        static byte[] Slice(byte[] a, int start, int len)
        {
            byte[] r = new byte[len];
            Buffer.BlockCopy(a, start, r, 0, len);
            return r;
        }

        static int IndexOf(byte[] haystack, byte[] needle, int start)
        {
            int n = needle.Length;
            if (n == 0) return -1;
            int last = haystack.Length - n;
            for (int i = start; i <= last; i++)
            {
                int j = 0;
                while (j < n && haystack[i + j] == needle[j]) j++;
                if (j == n) return i;
            }
            return -1;
        }

        static int ReadFull(Stream s, byte[] buf, int size)
        {
            int total = 0;
            while (total < size)
            {
                int n = s.Read(buf, total, size - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        static bool SlowEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        static string Md5(byte[] data)
        {
            using (var md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(data);
                var sb = new StringBuilder(32);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }

    // ==================== 导出 ====================

    static class Exporter
    {
        static string _ffmpeg;
        static bool _ffmpegSearched;
        public static int LastRawWxgf;

        public static int Export(List<EmojiPack> packs, string root, Action<int, int, string> progress, out int failed)
        {
            LastRawWxgf = 0;
            int total = 0, done = 0;
            foreach (var p in packs) foreach (var it in p.Items) if (it.Selected) total++;
            failed = 0;

            foreach (var pack in packs)
            {
                int selectedCount = 0;
                foreach (var it in pack.Items) if (it.Selected) selectedCount++;
                if (selectedCount == 0) continue;

                bool mine = pack.IsMine;
                string dir = mine ? Path.Combine(root, "我的表情") : Path.Combine(root, "合集", Scanner.Sanitize(pack.Name));
                Directory.CreateDirectory(dir);

                var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                int index = 0;
                foreach (var item in pack.Items)
                {
                    if (!item.Selected) continue;
                    index++;
                    string ext = item.Ext;
                    byte[] data = item.Data;
                    string outPath;

                    if (mine)
                    {
                        string baseName = string.Format("{0:000}_{1}", index, item.Md5.Substring(0, Math.Min(6, item.Md5.Length)));
                        outPath = Path.Combine(dir, baseName + "." + ext);
                    }
                    else
                    {
                        string label = Scanner.Sanitize(item.Caption);
                        if (label.Length == 0) label = item.Md5.Substring(0, Math.Min(8, item.Md5.Length));
                        string key = label + "." + ext;
                        int count;
                        used.TryGetValue(key, out count);
                        used[key] = count + 1;
                        string baseName = string.Format("{0:00}_{1}", item.Sort, label);
                        if (count > 0) baseName += "_" + (count + 1);
                        outPath = Path.Combine(dir, baseName + "." + ext);
                    }

                    try
                    {
                        if (ext == "wxgf")
                        {
                            string gif = TryConvertWxgf(data, outPath);
                            if (gif != null)
                            {
                                done++;
                                progress(done, total, Path.GetFileName(gif));
                                continue;
                            }
                            LastRawWxgf++;
                        }
                        File.WriteAllBytes(outPath, data);
                        done++;
                        progress(done, total, Path.GetFileName(outPath));
                    }
                    catch
                    {
                        failed++;
                        done++;
                        progress(done, total, "失败: " + Path.GetFileName(outPath));
                    }
                }
            }
            return done - failed;
        }

        static string TryConvertWxgf(byte[] data, string outPath)
        {
            string ff = FindFfmpeg();
            if (ff == null) return null;
            string gifPath = Path.ChangeExtension(outPath, ".gif");
            string tmp = Path.Combine(Path.GetTempPath(), "wxemoji_" + Guid.NewGuid().ToString("N") + ".hevc");
            try
            {
                int off = (data.Length > 16 && data[0] == 'w') ? 16 : 0;
                byte[] body = new byte[data.Length - off];
                Buffer.BlockCopy(data, off, body, 0, body.Length);
                File.WriteAllBytes(tmp, body);
                var psi = new ProcessStartInfo(ff,
                    "-hide_banner -loglevel error -y -f hevc -i \"" + tmp + "\" " +
                    "-vf \"setpts=PTS*3,split[s0][s1];[s0]palettegen=reserve_transparent=1[p];[s1][p]paletteuse=alpha_threshold=128\" " +
                    "-vsync 0 -loop 0 \"" + gifPath + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (var p = Process.Start(psi)) p.WaitForExit(30000);
                if (File.Exists(gifPath) && new FileInfo(gifPath).Length > 100)
                {
                    try
                    {
                        bool single = false;
                        Bitmap copy = null;
                        using (var im = Image.FromFile(gifPath))
                        {
                            single = im.GetFrameCount(System.Drawing.Imaging.FrameDimension.Time) <= 1;
                            if (single)
                            {
                                copy = new Bitmap(im.Width, im.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                                using (var g = Graphics.FromImage(copy))
                                {
                                    g.Clear(Color.Transparent);
                                    g.DrawImage(im, 0, 0, im.Width, im.Height);
                                }
                            }
                        }
                        if (single && copy != null)
                        {
                            string pngPath = Path.ChangeExtension(outPath, ".png");
                            copy.Save(pngPath, System.Drawing.Imaging.ImageFormat.Png);
                            copy.Dispose();
                            File.Delete(gifPath);
                            return pngPath;
                        }
                    }
                    catch { }
                    return gifPath;
                }
                return null;
            }
            catch { return null; }
            finally { try { File.Delete(tmp); } catch { } }
        }

        public static string FindFfmpeg()
        {
            if (_ffmpegSearched) return _ffmpeg;
            _ffmpegSearched = true;
            var candidates = new List<string>();
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe"));
            string path = Environment.GetEnvironmentVariable("PATH");
            if (path != null)
            {
                foreach (string d in path.Split(';'))
                {
                    if (d.Trim().Length == 0) continue;
                    try { candidates.Add(Path.Combine(d.Trim(), "ffmpeg.exe")); } catch { }
                }
            }
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            try
            {
                foreach (string f in Directory.GetFiles(Path.Combine(home, ".vscode", "extensions"), "ffmpeg.exe", SearchOption.AllDirectories))
                    candidates.Add(f);
            }
            catch { }
            foreach (string f in candidates)
            {
                try
                {
                    if (!File.Exists(f)) continue;
                    var psi = new ProcessStartInfo(f, "-version");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    using (var p = Process.Start(psi))
                    {
                        string text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                        p.WaitForExit(3000);
                        if (text.IndexOf("ffmpeg version", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            _ffmpeg = f;
                            return _ffmpeg;
                        }
                    }
                }
                catch { }
            }
            return null;
        }
    }

    // ==================== 控件 ====================

    class SearchBox : Panel
    {
        TextBox _box;
        public event EventHandler QueryChanged;
        string _placeholder = "搜索合集…";
        Rectangle _clearRect;
        Font _fClear = new Font("Microsoft YaHei UI", 11f);
        bool _showingPlaceholder;
        bool _suppress;

        protected override void Dispose(bool disposing)
        {
            if (disposing) _fClear.Dispose();
            base.Dispose(disposing);
        }

        public string Query { get { return _showingPlaceholder ? "" : _box.Text; } }

        public SearchBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(243, 244, 246);
            _box = new TextBox();
            _box.BorderStyle = BorderStyle.None;
            _box.BackColor = BackColor;
            _box.Font = new Font("Microsoft YaHei UI", 9.5f);
            _box.ForeColor = Color.FromArgb(40, 40, 40);
            _box.TextChanged += delegate
            {
                if (_suppress) return;
                if (_showingPlaceholder)
                {
                    if (_box.Text == _placeholder) return;
                    _showingPlaceholder = false;
                    _box.ForeColor = Color.FromArgb(40, 40, 40);
                }
                if (_box.Text.Length == 0 && !_box.Focused)
                {
                    ShowPlaceholder();
                    if (QueryChanged != null) QueryChanged(this, EventArgs.Empty);
                    return;
                }
                Invalidate();
                if (QueryChanged != null) QueryChanged(this, EventArgs.Empty);
            };
            _box.GotFocus += delegate
            {
                if (_showingPlaceholder)
                {
                    _suppress = true;
                    _showingPlaceholder = false;
                    _box.Text = "";
                    _box.ForeColor = Color.FromArgb(40, 40, 40);
                    _suppress = false;
                }
            };
            _box.LostFocus += delegate
            {
                if (_box.Text.Length == 0) ShowPlaceholder();
            };
            Controls.Add(_box);
            ShowPlaceholder();
        }

        void ShowPlaceholder()
        {
            _suppress = true;
            _showingPlaceholder = true;
            _box.Text = _placeholder;
            _box.ForeColor = Color.FromArgb(160, 160, 160);
            _suppress = false;
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            _box.Width = Math.Max(10, Width - 76);
            _box.Top = Math.Max(0, (Height - _box.PreferredHeight) / 2 - 1);
            _box.Left = 36;
            _clearRect = new Rectangle(Width - 30, (Height - 20) / 2, 20, 20);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = ImageUtil.Round(new Rectangle(0, 0, Width - 1, Height - 1), 9))
            using (var b = new SolidBrush(BackColor))
            {
                g.FillPath(b, path);
                if (Focused || _box.Focused)
                    using (var pen = new Pen(Color.FromArgb(7, 193, 96), 1.2f)) g.DrawPath(pen, path);
            }
            using (var pen = new Pen(Color.FromArgb(140, 145, 150), 1.7f))
            {
                g.DrawEllipse(pen, 13, Height / 2 - 8, 12, 12);
                g.DrawLine(pen, 24, Height / 2 + 3, 29, Height / 2 + 8);
            }
            if (!_showingPlaceholder)
            {
                TextRenderer.DrawText(g, "×", _fClear, _clearRect, Color.FromArgb(150, 150, 150),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!_showingPlaceholder && _box.Text.Length > 0 && _clearRect.Contains(e.Location))
            {
                _box.Text = "";
                ShowPlaceholder();
            }
            _box.Focus();
        }
    }

    class FlatButton : Control
    {
        public bool Primary;
        public int Radius = 8;
        bool _hover, _down;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei UI", 9f);
            Size = new Size(88, 32);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill = Primary ? Color.FromArgb(7, 193, 96) : Color.FromArgb(244, 245, 247);
            Color text = Primary ? Color.White : Color.FromArgb(70, 70, 70);
            if (!Enabled) { fill = Color.FromArgb(235, 235, 235); text = Color.FromArgb(170, 170, 170); }
            else if (_down && Primary) fill = Color.FromArgb(6, 170, 85);
            else if (_hover && Primary) fill = Color.FromArgb(8, 205, 102);
            else if (_hover) fill = Color.FromArgb(236, 238, 241);
            using (var path = ImageUtil.Round(new Rectangle(0, 0, Width - 1, Height - 1), Radius))
            using (var b = new SolidBrush(fill))
                g.FillPath(b, path);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    class EmojiTile : Control
    {
        public EmojiItem Item;
        public int Index;
        public MainForm Owner;
        bool _hover;
        Font _fCap = new Font("Microsoft YaHei UI", 8f);
        Font _fPh = new Font("Microsoft YaHei UI", 10f);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _fCap.Dispose();
                _fPh.Dispose();
            }
            base.Dispose(disposing);
        }

        public EmojiTile(EmojiItem item, int index, MainForm owner)
        {
            Item = item;
            Index = index;
            Owner = owner;
            Size = new Size(90, 86);
            BackColor = Color.White;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e)
        {
            Item.Selected = !Item.Selected;
            Invalidate();
            if (Owner != null) Owner.OnItemSelectionChanged();
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = g.DpiX / 96f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (_hover)
                using (var b = new SolidBrush(Color.FromArgb(247, 250, 247))) g.FillRectangle(b, ClientRectangle);

            Rectangle imgRect = new Rectangle((Width - (int)(56 * s)) / 2, (int)(4 * s), (int)(56 * s), (int)(56 * s));
            Image img = Item.GetPreview();
            if (img != null)
            {
                using (var path = ImageUtil.Round(imgRect, (int)(8 * s)))
                {
                    var old = g.Clip;
                    g.SetClip(path);
                    using (var b = new SolidBrush(Color.FromArgb(246, 247, 248))) g.FillRectangle(b, imgRect);
                    float scale = Math.Min((float)imgRect.Width / img.Width, (float)imgRect.Height / img.Height);
                    int w = Math.Max(1, (int)(img.Width * scale)), h = Math.Max(1, (int)(img.Height * scale));
                    g.DrawImage(img, imgRect.X + (imgRect.Width - w) / 2, imgRect.Y + (imgRect.Height - h) / 2, w, h);
                    g.Clip = old;
                }
            }
            else
            {
                using (var b = new SolidBrush(Color.FromArgb(242, 243, 245))) g.FillRectangle(b, imgRect);
                TextRenderer.DrawText(g, "动", _fPh, imgRect, Color.FromArgb(170, 170, 170),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            string label = Item.Caption;
            if (string.IsNullOrEmpty(label)) label = string.Format("{0:000}", Index);
            TextRenderer.DrawText(g, label, _fCap,
                new Rectangle((int)(2 * s), (int)(62 * s), Width - (int)(4 * s), (int)(20 * s)), Color.FromArgb(90, 90, 90),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            DrawCheck(g, new Rectangle((int)(3 * s), (int)(3 * s), (int)(15 * s), (int)(15 * s)), Item.Selected);
        }

        public static void DrawCheck(Graphics g, Rectangle r, bool on)
        {
            float s = g.DpiX / 96f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (on)
            {
                using (var path = ImageUtil.Round(r, (int)(4 * s)))
                using (var b = new SolidBrush(Color.FromArgb(7, 193, 96)))
                    g.FillPath(b, path);
                using (var pen = new Pen(Color.White, 1.8f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLines(pen, new Point[] {
                        new Point(r.X + (int)(4 * s), r.Y + (int)(8 * s)),
                        new Point(r.X + (int)(7 * s), r.Y + (int)(11 * s)),
                        new Point(r.X + (int)(12 * s), r.Y + (int)(5 * s))
                    });
                }
            }
            else
            {
                using (var path = ImageUtil.Round(r, (int)(4 * s)))
                using (var pen = new Pen(Color.FromArgb(190, 195, 200), 1.3f * s))
                using (var b = new SolidBrush(Color.White))
                {
                    g.FillPath(b, path);
                    g.DrawPath(pen, path);
                }
            }
        }
    }

    class PackCard : Panel
    {
        public EmojiPack Pack;
        MainForm _owner;
        bool _expanded;
        List<EmojiTile> _tiles = new List<EmojiTile>();
        const int HeaderH = 78;
        Font _fName = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold);
        Font _fSub = new Font("Microsoft YaHei UI", 8.5f);

        public bool Expanded { get { return _expanded; } }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _fName.Dispose();
                _fSub.Dispose();
            }
            base.Dispose(disposing);
        }

        public PackCard(EmojiPack pack, MainForm owner)
        {
            Pack = pack;
            _owner = owner;
            BackColor = Color.FromArgb(247, 248, 249);
            Margin = new Padding(0, 0, 0, 10);
            float s;
            using (var g = CreateGraphics()) s = g.DpiX / 96f;
            Height = (int)Math.Round(HeaderH * s);
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void Toggle()
        {
            _expanded = !_expanded;
            BuildTiles();
            Invalidate();
            if (_owner != null) _owner.OnCardExpanded(this);
        }

        public void RefreshState()
        {
            foreach (var t in _tiles) t.Invalidate();
            Invalidate();
        }

        void BuildTiles()
        {
            foreach (var t in _tiles) { Controls.Remove(t); t.Dispose(); }
            _tiles.Clear();

            float s;
            using (var g = CreateGraphics()) s = g.DpiX / 96f;

            if (!_expanded)
            {
                Height = (int)Math.Round(HeaderH * s);
                return;
            }

            int pad = (int)Math.Round(18 * s);
            int tileW = (int)Math.Round(90 * s);
            int tileH = (int)Math.Round(86 * s);
            int count = Pack.Items.Count;
            int cols = Math.Max(1, (Width - pad * 2) / tileW);
            int rows = (count + cols - 1) / cols;
            for (int i = 0; i < count; i++)
            {
                var tile = new EmojiTile(Pack.Items[i], i + 1, _owner);
                tile.Size = new Size(tileW, tileH);
                tile.Location = new Point(pad + (i % cols) * tileW, (int)Math.Round(HeaderH * s) + (int)Math.Round(8 * s) + (i / cols) * tileH);
                Controls.Add(tile);
                _tiles.Add(tile);
            }
            Height = (int)Math.Round(HeaderH * s) + (int)Math.Round(8 * s) + Math.Max(1, rows) * tileH + (int)Math.Round(10 * s);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_expanded) BuildTiles();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float s = g.DpiX / 96f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var card = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = ImageUtil.Round(card, (int)Math.Round(12 * s)))
            using (var b = new SolidBrush(Color.White))
            using (var pen = new Pen(Color.FromArgb(236, 238, 240)))
            {
                g.FillPath(b, path);
                g.DrawPath(pen, path);
            }
            if (_expanded)
            {
                int headerH = (int)Math.Round(HeaderH * s);
                using (var pen = new Pen(Color.FromArgb(243, 245, 247)))
                    g.DrawLine(pen, (int)Math.Round(18 * s), headerH - 1, Width - (int)Math.Round(18 * s), headerH - 1);
            }

            // checkbox
            int sel = Pack.SelectedCount;
            int total = Pack.Items.Count;
            var cb = new Rectangle((int)Math.Round(20 * s), (int)Math.Round(28 * s), (int)Math.Round(20 * s), (int)Math.Round(20 * s));
            if (sel == total) EmojiTile.DrawCheck(g, cb, true);
            else if (sel == 0) EmojiTile.DrawCheck(g, cb, false);
            else
            {
                using (var path = ImageUtil.Round(cb, (int)Math.Round(5 * s)))
                using (var b = new SolidBrush(Color.FromArgb(7, 193, 96)))
                    g.FillPath(b, path);
                using (var pen = new Pen(Color.White, 2f * s))
                    g.DrawLine(pen, cb.X + (int)Math.Round(5 * s), cb.Y + (int)Math.Round(10 * s), cb.X + (int)Math.Round(15 * s), cb.Y + (int)Math.Round(10 * s));
            }

            // preview
            var pr = new Rectangle((int)Math.Round(54 * s), (int)Math.Round(17 * s), (int)Math.Round(44 * s), (int)Math.Round(44 * s));
            Image img = Pack.GetPreview();
            using (var path = ImageUtil.Round(pr, (int)Math.Round(10 * s)))
            {
                var old = g.Clip;
                g.SetClip(path);
                using (var b = new SolidBrush(Color.FromArgb(246, 247, 248))) g.FillRectangle(b, pr);
                if (img != null)
                {
                    float scale = Math.Min((float)pr.Width / img.Width, (float)pr.Height / img.Height);
                    int w = Math.Max(1, (int)(img.Width * scale)), h = Math.Max(1, (int)(img.Height * scale));
                    g.DrawImage(img, pr.X + (pr.Width - w) / 2, pr.Y + (pr.Height - h) / 2, w, h);
                }
                g.Clip = old;
            }

            var nameRect = new Rectangle((int)Math.Round(112 * s), (int)Math.Round(14 * s), Width - (int)Math.Round(240 * s), (int)Math.Round(26 * s));
            TextRenderer.DrawText(g, Pack.Name, _fName,
                nameRect, Color.FromArgb(30, 30, 30), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, Pack.Subtitle, _fSub,
                new Rectangle((int)Math.Round(113 * s), (int)Math.Round(40 * s), Width - (int)Math.Round(240 * s), (int)Math.Round(20 * s)), Color.FromArgb(150, 150, 150),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            string count = sel + "/" + total;
            TextRenderer.DrawText(g, count, _fSub,
                new Rectangle(Width - (int)Math.Round(150 * s), (int)Math.Round(28 * s), (int)Math.Round(80 * s), (int)Math.Round(20 * s)), Color.FromArgb(150, 150, 150),
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            // chevron
            var c = new Point(Width - (int)Math.Round(34 * s), (int)Math.Round(39 * s));
            using (var pen = new Pen(Color.FromArgb(140, 145, 150), 1.8f * s))
            {
                int dx = (int)Math.Round(4 * s), dy = (int)Math.Round(2 * s);
                if (_expanded)
                {
                    g.DrawLines(pen, new Point[] { new Point(c.X - dx, c.Y + dy), new Point(c.X, c.Y - dy), new Point(c.X + dx, c.Y + dy) });
                }
                else
                {
                    g.DrawLines(pen, new Point[] { new Point(c.X - dx, c.Y - dy), new Point(c.X, c.Y + dy), new Point(c.X + dx, c.Y - dy) });
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            float s;
            using (var g = CreateGraphics()) s = g.DpiX / 96f;
            if (e.X <= 50 * s && e.Y <= 60 * s)
            {
                bool all = Pack.SelectedCount == Pack.Items.Count;
                foreach (var it in Pack.Items) it.Selected = !all;
                if (_owner != null) _owner.OnItemSelectionChanged();
                RefreshState();
                return;
            }
            if (e.Y < HeaderH) Toggle();
        }
    }

    // ==================== 主窗口 ====================

    class MainForm : Form
    {
        FlowLayoutPanel _flow;
        SearchBox _search;
        Label _status;
        Label _count;
        TextBox _pathBox;
        FlatButton _exportBtn;
        FlatButton _openBtn;
        ProgressBar _progress;
        Panel _bottom;
        List<PackCard> _cards = new List<PackCard>();
        Label _emptyLabel;
        ScanResult _result;
        string _manualDataPath = "";
        string _outputDir;
        bool _scanning;
        bool _exporting;

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            float scale;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            if (scale > 1.01f)
            {
                SuspendLayout();
                Scale(new SizeF(scale, scale));
                ClientSize = new Size((int)Math.Round(880 * scale), (int)Math.Round(520 * scale));
                ResumeLayout(true);
            }
        }

        public MainForm()
        {
            Text = "微信表情导出 · 轻量版";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(880, 520);
            MinimumSize = new Size(720, 460);
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9f);
            DoubleBuffered = true;
            _outputDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "微信表情导出");
            LoadSettings();
            TrySetIcon();

            var header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 132;
            header.Width = ClientSize.Width;
            header.BackColor = Color.White;
            header.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(238, 239, 241)))
                    e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            };
            Controls.Add(header);

            var title = new Label();
            title.Text = "微信表情导出";
            title.Font = new Font("Microsoft YaHei UI", 18f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(25, 25, 25);
            title.AutoSize = true;
            title.Location = new Point(24, 18);
            header.Controls.Add(title);

            _status = new Label();
            _status.Text = "正在读取微信表情…";
            _status.Font = new Font("Microsoft YaHei UI", 9f);
            _status.ForeColor = Color.FromArgb(150, 150, 150);
            _status.AutoSize = false;
            _status.AutoEllipsis = true;
            _status.Size = new Size(760, 22);
            _status.Location = new Point(26, 55);
            header.Controls.Add(_status);

            _search = new SearchBox();
            _search.Location = new Point(24, 84);
            _search.Size = new Size(360, 36);
            _search.QueryChanged += delegate { ApplyFilter(); };
            header.Controls.Add(_search);

            var selectAll = new FlatButton();
            selectAll.Text = "全选";
            selectAll.Size = new Size(66, 32);
            selectAll.Location = new Point(header.Width - 250, 86);
            selectAll.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            selectAll.Click += delegate { SetAllSelected(true); };
            header.Controls.Add(selectAll);

            var selectNone = new FlatButton();
            selectNone.Text = "全不选";
            selectNone.Size = new Size(74, 32);
            selectNone.Location = new Point(header.Width - 178, 86);
            selectNone.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            selectNone.Click += delegate { SetAllSelected(false); };
            header.Controls.Add(selectNone);

            var refresh = new FlatButton();
            refresh.Text = "刷新";
            refresh.Size = new Size(62, 32);
            refresh.Location = new Point(header.Width - 98, 86);
            refresh.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            refresh.Click += delegate { StartScan(); };
            header.Controls.Add(refresh);

            var pickDir = new FlatButton();
            pickDir.Text = "数据目录";
            pickDir.Size = new Size(74, 32);
            pickDir.Location = new Point(header.Width - 330, 86);
            pickDir.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            pickDir.Click += delegate { ChooseDataDirectory(); };
            header.Controls.Add(pickDir);

            _flow = new BufferedFlowPanel();
            _flow.Dock = DockStyle.Fill;
            _flow.FlowDirection = FlowDirection.TopDown;
            _flow.WrapContents = false;
            _flow.AutoScroll = true;
            _flow.TabStop = true;
            _flow.BackColor = Color.FromArgb(247, 248, 249);
            _flow.Padding = new Padding(20, 18, 20, 20);
            _flow.Resize += delegate { ResizeCards(); };
            Controls.Add(_flow);
            _flow.BringToFront();

            _bottom = new Panel();
            _bottom.Dock = DockStyle.Bottom;
            _bottom.Height = 78;
            _bottom.Width = ClientSize.Width;
            _bottom.BackColor = Color.White;
            _bottom.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(238, 239, 241)))
                    e.Graphics.DrawLine(pen, 0, 0, _bottom.Width, 0);
            };
            Controls.Add(_bottom);

            var outLabel = new Label();
            outLabel.Text = "输出到";
            outLabel.AutoSize = true;
            outLabel.ForeColor = Color.FromArgb(130, 130, 130);
            outLabel.Location = new Point(24, 30);
            _bottom.Controls.Add(outLabel);

            var pathPanel = new Panel();
            pathPanel.BackColor = Color.FromArgb(245, 246, 248);
            pathPanel.Location = new Point(82, 22);
            pathPanel.Size = new Size(_bottom.Width - 430, 34);
            pathPanel.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            _bottom.Controls.Add(pathPanel);

            _pathBox = new TextBox();
            _pathBox.ReadOnly = true;
            _pathBox.BorderStyle = BorderStyle.None;
            _pathBox.BackColor = Color.FromArgb(245, 246, 248);
            _pathBox.ForeColor = Color.FromArgb(70, 70, 70);
            _pathBox.Location = new Point(10, 8);
            _pathBox.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            _pathBox.Text = _outputDir;
            pathPanel.Controls.Add(_pathBox);
            _pathBox.Width = pathPanel.Width - 20;
            pathPanel.Resize += delegate { _pathBox.Width = pathPanel.Width - 20; };

            var changeBtn = new FlatButton();
            changeBtn.Text = "更改";
            changeBtn.Size = new Size(56, 30);
            changeBtn.Location = new Point(_bottom.Width - 340, 24);
            changeBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            changeBtn.Click += delegate { ChooseFolder(); };
            _bottom.Controls.Add(changeBtn);

            _openBtn = new FlatButton();
            _openBtn.Text = "打开文件夹";
            _openBtn.Size = new Size(92, 30);
            _openBtn.Location = new Point(_bottom.Width - 276, 24);
            _openBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _openBtn.Enabled = false;
            _openBtn.Click += delegate { OpenFolder(); };
            _bottom.Controls.Add(_openBtn);

            _exportBtn = new FlatButton();
            _exportBtn.Primary = true;
            _exportBtn.Text = "导出";
            _exportBtn.Size = new Size(150, 36);
            _exportBtn.Location = new Point(_bottom.Width - 170, 20);
            _exportBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _exportBtn.Enabled = false;
            _exportBtn.Click += delegate { StartExport(); };
            _bottom.Controls.Add(_exportBtn);

            _count = new Label();
            _count.AutoSize = true;
            _count.Font = new Font("Microsoft YaHei UI", 8.5f);
            _count.ForeColor = Color.FromArgb(150, 150, 150);
            _count.Location = new Point(84, 57);
            _bottom.Controls.Add(_count);

            _progress = new ProgressBar();
            _progress.Style = ProgressBarStyle.Marquee;
            _progress.MarqueeAnimationSpeed = 22;
            _progress.Size = new Size(130, 4);
            _progress.Location = new Point(_bottom.Width - 170, 62);
            _progress.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _progress.Visible = false;
            _bottom.Controls.Add(_progress);

            Load += delegate
            {
                StartScan();
                BeginInvoke(new Action(delegate { _flow.Focus(); }));
            };
        }

        void TrySetIcon()
        {
            try
            {
                var bmp = new Bitmap(32, 32);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (var b = new SolidBrush(Color.FromArgb(7, 193, 96)))
                        g.FillEllipse(b, 1, 1, 30, 30);
                    using (var pen = new Pen(Color.White, 2f))
                    {
                        g.DrawArc(pen, 9, 9, 14, 12, 20, 140);
                        g.DrawEllipse(pen, 11, 12, 2, 2);
                        g.DrawEllipse(pen, 19, 12, 2, 2);
                    }
                }
                Icon = Icon.FromHandle(bmp.GetHicon());
            }
            catch { }
        }

        static string SettingsDir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "wechat-emoji-lite");
            }
        }

        void LoadSettings()
        {
            try
            {
                string f = Path.Combine(SettingsDir, "datadir.txt");
                if (!File.Exists(f)) return;
                string p = File.ReadAllText(f).Trim();
                if (p.Length > 0 && Directory.Exists(p)) _manualDataPath = p;
            }
            catch { }
        }

        void SaveManualPath(string p)
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                File.WriteAllText(Path.Combine(SettingsDir, "datadir.txt"), p, new UTF8Encoding(false));
            }
            catch { }
        }

        void ChooseDataDirectory()
        {
            if (_scanning || _exporting) return;
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择微信 4.x 数据目录（xwechat_files 文件夹，或里面的 wxid_... 账号文件夹）";
                dlg.ShowNewFolderButton = false;
                string start = _manualDataPath;
                if (string.IsNullOrEmpty(start) || !Directory.Exists(start))
                {
                    string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    string xwf = Path.Combine(docs, "xwechat_files");
                    start = Directory.Exists(xwf) ? xwf : docs;
                }
                try { dlg.SelectedPath = start; }
                catch { }
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var accs = Scanner.ResolveManualAccounts(dlg.SelectedPath);
                if (accs.Count == 0)
                {
                    MessageBox.Show(this,
                        "这个目录下没有找到微信 4.x 的账号数据。\n请选择 xwechat_files 文件夹，或里面的 wxid_... 账号文件夹。",
                        "微信表情导出", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                _manualDataPath = dlg.SelectedPath;
                SaveManualPath(_manualDataPath);
                StartScan();
            }
        }

        void ChooseFolder()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择导出目录";
                dlg.SelectedPath = _outputDir;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _outputDir = dlg.SelectedPath;
                    _pathBox.Text = _outputDir;
                }
            }
        }

        void OpenFolder()
        {
            try { Process.Start("explorer.exe", _outputDir); }
            catch { }
        }

        // ---------- 扫描 ----------

        void StartScan()
        {
            if (_scanning || _exporting) return;
            _scanning = true;
            _exportBtn.Enabled = false;
            _status.Text = "正在读取微信表情…";
            foreach (var c in _cards) c.Dispose();
            _cards.Clear();
            _emptyLabel = null;
            _flow.Controls.Clear();
            _flow.Refresh();

            var th = new Thread(delegate()
            {
                try
                {
                    var result = Scanner.Scan(delegate(string msg) { Post(delegate { _status.Text = msg; }); }, _manualDataPath);
                    Post(delegate { OnScanned(result); });
                }
                catch (Exception ex)
                {
                    Post(delegate { OnScanError(ex.Message); });
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        void Post(Action a)
        {
            try { BeginInvoke(a); }
            catch { }
        }

        void OnScanned(ScanResult result)
        {
            _scanning = false;
            _result = result;
            if (result.Packs.Count == 0)
            {
                _status.Text = string.Format("已检测到微信账号 {0}，但还没有可导出的表情", result.Account);
                _exportBtn.Enabled = false;
                _progress.Visible = false;
                var lbl = new Label();
                lbl.AutoSize = false;
                lbl.TextAlign = ContentAlignment.MiddleCenter;
                lbl.ForeColor = Color.FromArgb(120, 120, 120);
                lbl.BackColor = Color.Transparent;
                lbl.Font = new Font("Microsoft YaHei UI", 10f);
                lbl.Text = string.IsNullOrEmpty(result.Notice)
                    ? "已检测到微信账号，但本机还没有可导出的表情缓存。\n请先在微信里打开表情面板或使用一次表情，然后点“刷新”。"
                    : result.Notice;
                lbl.Size = new Size(Math.Max(320, _flow.ClientSize.Width - 80), 140);
                lbl.Margin = new Padding(0, 30, 0, 0);
                _emptyLabel = lbl;
                _flow.Controls.Add(lbl);
                UpdateCounts();
                return;
            }
            foreach (var pack in result.Packs)
            {
                var card = new PackCard(pack, this);
                _cards.Add(card);
                _flow.Controls.Add(card);
            }
            ResizeCards();
            int total = 0;
            foreach (var p in result.Packs) total += p.Items.Count;
            int packs = 0;
            foreach (var p in result.Packs) if (!p.IsMine) packs++;
            _status.Text = string.Format("账号 {0} · {1} 个合集 · 我的表情 {2} 个 · 共 {3} 个", result.Account, packs, result.MineCount, total);
            _exportBtn.Enabled = true;
            _progress.Visible = false;
            ApplyFilter();
            UpdateCounts();
        }

        void OnScanError(string message)
        {
            _scanning = false;
            _status.Text = "读取失败";
            _exportBtn.Enabled = false;
            try
            {
                string log = Path.Combine(Path.GetTempPath(), "wechat-emoji-lite.log");
                File.AppendAllText(log, string.Format("[{0}] {1}{2}", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), message.Replace("\r", "").Replace("\n", " | "), Environment.NewLine), Encoding.UTF8);
            }
            catch { }
            MessageBox.Show(this, message + "\n\n（诊断信息已记录到 %TEMP%\\wechat-emoji-lite.log）", "微信表情导出", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        void ResizeCards()
        {
            int width = _flow.ClientSize.Width - _flow.Padding.Horizontal - 22;
            if (width < 300) width = 300;
            foreach (var c in _cards) c.Width = width;
            if (_emptyLabel != null) _emptyLabel.Width = Math.Max(320, _flow.ClientSize.Width - 80);
        }

        void ApplyFilter()
        {
            string q = _search.Query.Trim();
            foreach (var c in _cards)
            {
                bool show;
                if (q.Length == 0) show = true;
                else show = c.Pack.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                c.Visible = show;
            }
            _flow.PerformLayout();
        }

        void SetAllSelected(bool value)
        {
            if (_result == null) return;
            foreach (var p in _result.Packs)
                foreach (var it in p.Items) it.Selected = value;
            foreach (var c in _cards) c.RefreshState();
            UpdateCounts();
        }

        public void OnItemSelectionChanged()
        {
            foreach (var c in _cards) c.RefreshState();
            UpdateCounts();
        }

        public void OnCardExpanded(PackCard card)
        {
            // 展开后让它完整显形
            if (card.Expanded) _flow.ScrollControlIntoView(card);
        }

        void UpdateCounts()
        {
            if (_result == null) return;
            int total = 0, sel = 0;
            foreach (var p in _result.Packs)
            {
                total += p.Items.Count;
                sel += p.SelectedCount;
            }
            _count.Text = string.Format("已选 {0} / {1} 个表情", sel, total);
            _exportBtn.Text = string.Format("导出 ({0})", sel);
            _exportBtn.Enabled = sel > 0 && !_scanning && !_exporting;
        }

        // ---------- 导出 ----------

        void StartExport()
        {
            if (_result == null || _exporting) return;
            int total = 0;
            foreach (var p in _result.Packs) total += p.SelectedCount;
            if (total == 0)
            {
                MessageBox.Show(this, "请先选择要导出的表情。", "微信表情导出", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try { Directory.CreateDirectory(_outputDir); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法创建输出目录：\n" + ex.Message, "微信表情导出", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _exporting = true;
            _exportBtn.Enabled = false;
            _progress.Visible = true;
            _status.Text = "正在导出…";

            var th = new Thread(delegate()
            {
                int failed;
                try
                {
                    int ok = Exporter.Export(_result.Packs, _outputDir, delegate(int done, int all, string name)
                    {
                        Post(delegate { _status.Text = string.Format("正在导出 {0}/{1}  ·  {2}", done, all, name); });
                    }, out failed);
                    Post(delegate { OnExportDone(ok, failed); });
                }
                catch (Exception ex)
                {
                    Post(delegate
                    {
                        _exporting = false;
                        _progress.Visible = false;
                        _exportBtn.Enabled = true;
                        _status.Text = "导出失败";
                        MessageBox.Show(this, ex.Message, "微信表情导出", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        void OnExportDone(int ok, int failed)
        {
            _exporting = false;
            _progress.Visible = false;
            _openBtn.Enabled = true;
            _status.Text = failed > 0
                ? string.Format("导出完成：成功 {0} 个，失败 {1} 个 → {2}", ok, failed, _outputDir)
                : string.Format("导出完成：共 {0} 个文件 → {1}", ok, _outputDir);
            if (Exporter.LastRawWxgf > 0)
                _status.Text += string.Format("（{0} 个动图未转码，已保存为 .wxgf）", Exporter.LastRawWxgf);
            UpdateCounts();
        }
    }

    class BufferedFlowPanel : FlowLayoutPanel
    {
        public BufferedFlowPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            // 保持 96 DPI 设计尺寸，OnLoad 里按 DeviceDpi 整体缩放，避免自定义绘制控件字体和边界不同步。
            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
