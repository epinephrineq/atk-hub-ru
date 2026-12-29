using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace AtkHubRuInstaller
{
    internal sealed class PatchMeta
    {
        public int curAsarVersion;
        public int appVersion;
        public List<string> modules = new List<string>();
        public Dictionary<string, string> patchedHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        public bool hasMainPatches;
        public bool hasShellPatches;
    }

    internal sealed class TextReplacement
    {
        public string find;
        public string replace;
    }

    internal sealed class ShellPatchFile
    {
        public string file;
        public List<TextReplacement> replacements = new List<TextReplacement>();
    }

    internal sealed class EmbeddedPayload
    {
        public PatchMeta Meta = new PatchMeta();
        public Dictionary<string, byte[]> MainReplacements = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        public List<ShellPatchFile> MainPatches = new List<ShellPatchFile>();
        public List<ShellPatchFile> ShellPatches = new List<ShellPatchFile>();
    }

    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 3 && args[0] == "--test")
            {
                try
                {
                    var payload = LoadEmbeddedPayload();
                    var mainTextMap = BuildShellPatchMap(payload.MainPatches);
                    AsarPatcher.PatchFile(args[1], args[2], payload.MainReplacements, mainTextMap, msg => { });
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.ToString());
                    return 1;
                }
            }

            if (args.Length >= 3 && args[0] == "--test-shell")
            {
                try
                {
                    var payload = LoadEmbeddedPayload();
                    var textMap = BuildShellPatchMap(payload.ShellPatches);
                    AsarPatcher.PatchFile(args[1], args[2], new Dictionary<string, byte[]>(StringComparer.Ordinal), textMap, msg => { });
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.ToString());
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        internal static Dictionary<string, List<TextReplacement>> BuildShellPatchMap(List<ShellPatchFile> patches)
        {
            var map = new Dictionary<string, List<TextReplacement>>(StringComparer.Ordinal);
            if (patches == null) return map;
            foreach (var p in patches)
            {
                if (string.IsNullOrEmpty(p.file) || p.replacements == null) continue;
                map[p.file.Replace('\\', '/').TrimStart('/')] = p.replacements;
            }
            return map;
        }

        internal static EmbeddedPayload LoadEmbeddedPayload()
        {
            var payload = new EmbeddedPayload();
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var asm = Assembly.GetExecutingAssembly();
            using (var resStream = asm.GetManifestResourceStream("payload.zip"))
            {
                if (resStream == null)
                    throw new InvalidOperationException("Встроенный архив локализации (payload.zip) не найден.");
                using (var zip = new ZipArchive(resStream, ZipArchiveMode.Read))
                {
                    foreach (var entry in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        using (var es = entry.Open())
                        using (var ms = new MemoryStream())
                        {
                            es.CopyTo(ms);
                            string norm = entry.FullName.Replace('\\', '/').TrimStart('/');
                            if (norm == "patch_meta.json")
                            {
                                var m = serializer.Deserialize<PatchMeta>(Encoding.UTF8.GetString(ms.ToArray()));
                                if (m != null) payload.Meta = m;
                            }
                            else if (norm == "main_patches.json")
                            {
                                var mp = serializer.Deserialize<List<ShellPatchFile>>(Encoding.UTF8.GetString(ms.ToArray()));
                                if (mp != null) payload.MainPatches = mp;
                            }
                            else if (norm == "shell_patches.json")
                            {
                                var sp = serializer.Deserialize<List<ShellPatchFile>>(Encoding.UTF8.GetString(ms.ToArray()));
                                if (sp != null) payload.ShellPatches = sp;
                            }
                            else
                            {
                                payload.MainReplacements[norm] = ms.ToArray();
                            }
                        }
                    }
                }
            }
            if (payload.Meta.modules.Count == 0)
            {
                foreach (var k in payload.MainReplacements.Keys) payload.Meta.modules.Add(k);
            }
            return payload;
        }

        internal static bool ReadAppEnv(string atkHubDir, out int curAsarVersion, out int appVersion)
        {
            curAsarVersion = -1;
            appVersion = -1;
            string envPath = Path.Combine(atkHubDir, "resources", "app-env.json");
            if (!File.Exists(envPath)) return false;
            try
            {
                var serializer = new JavaScriptSerializer();
                var dict = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(envPath, Encoding.UTF8));
                if (dict != null)
                {
                    object v;
                    if (dict.TryGetValue("CUR_ASAR_VERSION", out v)) curAsarVersion = Convert.ToInt32(v);
                    if (dict.TryGetValue("APP_VERSION", out v)) appVersion = Convert.ToInt32(v);
                    return curAsarVersion >= 0 && appVersion >= 0;
                }
            }
            catch { }
            return false;
        }
    }

    internal static class AsarPatcher
    {
        private const int BlockSize = 4194304;

        public static Dictionary<string, string> ReadEntryHashes(string asarPath, IEnumerable<string> targetPaths)
        {
            var targets = new HashSet<string>(targetPaths, StringComparer.Ordinal);
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };

            using (var src = new FileStream(asarPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var br = new BinaryReader(src))
            {
                uint u0 = br.ReadUInt32();
                uint headerSize = br.ReadUInt32();
                br.ReadUInt32();
                uint jsonLen = br.ReadUInt32();
                if (u0 != 4)
                    throw new InvalidDataException("Некорректный заголовок ASAR.");

                byte[] jsonBytes = br.ReadBytes((int)jsonLen);
                long srcBaseOffset = 8L + headerSize;
                var index = serializer.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(jsonBytes));
                var entries = new List<AsarEntry>();
                CollectEntries(index, "", entries);

                using (var sha = SHA256.Create())
                {
                    foreach (var entry in entries)
                    {
                        if (!targets.Contains(entry.Path)) continue;
                        src.Seek(srcBaseOffset + entry.OrigOffset, SeekOrigin.Begin);
                        byte[] data = br.ReadBytes(entry.OrigSize);
                        if (data.Length == entry.OrigSize)
                            hashes[entry.Path] = BytesToHex(sha.ComputeHash(data));
                    }
                }
            }
            return hashes;
        }

        public static bool HasAllEntries(string asarPath, IEnumerable<string> targetPaths, out List<string> missing)
        {
            var targets = new List<string>(targetPaths);
            var found = ReadEntryHashes(asarPath, targets);
            missing = new List<string>();
            foreach (var t in targets)
            {
                if (!found.ContainsKey(t))
                    missing.Add(t);
            }
            return missing.Count == 0;
        }

        public static bool MatchesHashes(Dictionary<string, string> actual, Dictionary<string, string> expected)
        {
            if (expected == null || expected.Count == 0) return false;
            foreach (var kv in expected)
            {
                string act;
                if (!actual.TryGetValue(kv.Key, out act) || !string.Equals(act, kv.Value, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        public static bool AreTextPatchesAlreadyApplied(string asarPath, Dictionary<string, List<TextReplacement>> textPatches)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
            using (var src = new FileStream(asarPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var br = new BinaryReader(src))
            {
                uint u0 = br.ReadUInt32();
                uint headerSize = br.ReadUInt32();
                br.ReadUInt32();
                uint jsonLen = br.ReadUInt32();
                if (u0 != 4) return false;

                byte[] jsonBytes = br.ReadBytes((int)jsonLen);
                long srcBaseOffset = 8L + headerSize;
                var index = serializer.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(jsonBytes));
                var entries = new List<AsarEntry>();
                CollectEntries(index, "", entries);

                int foundFiles = 0;
                foreach (var entry in entries)
                {
                    List<TextReplacement> rules;
                    if (!textPatches.TryGetValue(entry.Path, out rules)) continue;
                    foundFiles++;
                    src.Seek(srcBaseOffset + entry.OrigOffset, SeekOrigin.Begin);
                    string text = Encoding.UTF8.GetString(br.ReadBytes(entry.OrigSize));
                    foreach (var r in rules)
                    {
                        if (text.Contains(r.find) || !text.Contains(r.replace))
                            return false;
                    }
                }
                return foundFiles == textPatches.Count;
            }
        }

        private static string ApplyTextReplacements(string filePath, string content, List<TextReplacement> rules, out int appliedCount)
        {
            appliedCount = 0;
            string updated = content;
            foreach (var r in rules)
            {
                int idx = updated.IndexOf(r.find, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    updated = updated.Replace(r.find, r.replace);
                    appliedCount++;
                }
                else if (updated.IndexOf(r.replace, StringComparison.Ordinal) >= 0)
                {
                    // Already replaced in this file
                    continue;
                }
                else
                {
                    throw new InvalidOperationException(
                        "В файле " + filePath + " не найден ожидаемый фрагмент: " + r.find +
                        ". Возможно, структура app.asar изменилась."
                    );
                }
            }
            return updated;
        }

        public static void PatchFile(
            string sourceAsar,
            string destAsar,
            Dictionary<string, byte[]> replacements,
            Dictionary<string, List<TextReplacement>> textPatches,
            Action<string> log)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
            string tempOut = destAsar + ".tmp";
            if (textPatches == null) textPatches = new Dictionary<string, List<TextReplacement>>(StringComparer.Ordinal);

            try
            {
                using (var src = new FileStream(sourceAsar, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var br = new BinaryReader(src))
                {
                    uint u0 = br.ReadUInt32();
                    uint headerSize = br.ReadUInt32();
                    br.ReadUInt32();
                    uint jsonLen = br.ReadUInt32();

                    if (u0 != 4)
                        throw new InvalidDataException("Некорректный заголовок ASAR.");

                    byte[] jsonBytes = br.ReadBytes((int)jsonLen);
                    long srcBaseOffset = 8L + headerSize;

                    var index = serializer.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(jsonBytes));
                    var entries = new List<AsarEntry>();
                    CollectEntries(index, "", entries);

                    var matchedRep = new HashSet<string>(StringComparer.Ordinal);
                    var matchedText = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var e in entries)
                    {
                        if (replacements.ContainsKey(e.Path)) matchedRep.Add(e.Path);
                        if (textPatches.ContainsKey(e.Path)) matchedText.Add(e.Path);
                    }

                    var missing = new List<string>();
                    foreach (var k in replacements.Keys)
                        if (!matchedRep.Contains(k)) missing.Add(k);
                    foreach (var k in textPatches.Keys)
                        if (!matchedText.Contains(k)) missing.Add(k);
                    if (missing.Count > 0)
                    {
                        throw new InvalidOperationException(
                            "В " + Path.GetFileName(sourceAsar) + " не найдены ожидаемые файлы: " + string.Join(", ", missing) +
                            ". Возможно, ATK HUB обновился до другой версии."
                        );
                    }

                    var payloads = new List<byte[]>();
                    long curOffset = 0;

                    using (var sha = SHA256.Create())
                    {
                        foreach (var entry in entries)
                        {
                            byte[] data;
                            byte[] rep;
                            List<TextReplacement> rules;
                            if (replacements.TryGetValue(entry.Path, out rep))
                            {
                                data = rep;
                                log("Обновлён файл: " + entry.Path + " (" + data.Length + " байт)");
                            }
                            else if (textPatches.TryGetValue(entry.Path, out rules))
                            {
                                src.Seek(srcBaseOffset + entry.OrigOffset, SeekOrigin.Begin);
                                byte[] origBytes = br.ReadBytes(entry.OrigSize);
                                if (origBytes.Length != entry.OrigSize)
                                    throw new EndOfStreamException("Неожиданный конец файла при чтении " + entry.Path);
                                int count;
                                string patchedText = ApplyTextReplacements(entry.Path, Encoding.UTF8.GetString(origBytes), rules, out count);
                                data = new UTF8Encoding(false).GetBytes(patchedText);
                                log("Переведены строки (" + count + "): " + entry.Path);
                            }
                            else
                            {
                                src.Seek(srcBaseOffset + entry.OrigOffset, SeekOrigin.Begin);
                                data = br.ReadBytes(entry.OrigSize);
                                if (data.Length != entry.OrigSize)
                                    throw new EndOfStreamException("Неожиданный конец файла при чтении " + entry.Path);
                            }

                            string fullHash = BytesToHex(sha.ComputeHash(data));
                            var blocks = new List<string>();
                            if (data.Length == 0)
                            {
                                blocks.Add(fullHash);
                            }
                            else
                            {
                                for (int pos = 0; pos < data.Length; pos += BlockSize)
                                {
                                    int len = Math.Min(BlockSize, data.Length - pos);
                                    blocks.Add(BytesToHex(sha.ComputeHash(data, pos, len)));
                                }
                            }

                            entry.Node["size"] = data.Length;
                            entry.Node["offset"] = curOffset.ToString();
                            entry.Node["integrity"] = new Dictionary<string, object>
                            {
                                { "algorithm", "SHA256" },
                                { "hash", fullHash },
                                { "blockSize", BlockSize },
                                { "blocks", blocks.ToArray() }
                            };

                            payloads.Add(data);
                            curOffset += data.Length;
                        }
                    }

                    byte[] newJsonBytes = new UTF8Encoding(false).GetBytes(serializer.Serialize(index));
                    int padLen = (4 - (newJsonBytes.Length % 4)) % 4;
                    uint newJsonLen = (uint)newJsonBytes.Length;
                    uint newU2 = (uint)(4 + newJsonBytes.Length + padLen);
                    uint newHeaderSize = newU2 + 4;

                    using (var dst = new FileStream(tempOut, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var bw = new BinaryWriter(dst))
                    {
                        bw.Write((uint)4);
                        bw.Write(newHeaderSize);
                        bw.Write(newU2);
                        bw.Write(newJsonLen);
                        bw.Write(newJsonBytes);
                        for (int i = 0; i < padLen; i++) bw.Write((byte)0);
                        foreach (var chunk in payloads)
                            bw.Write(chunk);
                    }
                }

                if (File.Exists(destAsar))
                    File.Delete(destAsar);
                File.Move(tempOut, destAsar);
            }
            catch
            {
                try
                {
                    if (File.Exists(tempOut)) File.Delete(tempOut);
                }
                catch { }
                throw;
            }
        }

        private sealed class AsarEntry
        {
            public string Path;
            public Dictionary<string, object> Node;
            public long OrigOffset;
            public int OrigSize;
        }

        private static void CollectEntries(Dictionary<string, object> node, string prefix, List<AsarEntry> list)
        {
            object filesObj;
            if (node.TryGetValue("files", out filesObj))
            {
                var files = filesObj as Dictionary<string, object>;
                if (files != null)
                {
                    foreach (var kv in files)
                    {
                        var child = kv.Value as Dictionary<string, object>;
                        if (child != null)
                        {
                            string next = string.IsNullOrEmpty(prefix) ? kv.Key : (prefix + "/" + kv.Key);
                            CollectEntries(child, next, list);
                        }
                    }
                    return;
                }
            }

            object unp;
            if (node.TryGetValue("unpacked", out unp) && unp is bool && (bool)unp)
                return;

            if (node.ContainsKey("offset") && node.ContainsKey("size"))
            {
                list.Add(new AsarEntry
                {
                    Path = prefix,
                    Node = node,
                    OrigOffset = Convert.ToInt64(node["offset"]),
                    OrigSize = Convert.ToInt32(node["size"])
                });
            }
        }

        private static string BytesToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes)
                sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly TextBox _pathBox;
        private readonly Button _browseBtn;
        private readonly CheckBox _launchCheck;
        private readonly Button _installBtn;
        private readonly Button _restoreBtn;
        private readonly TextBox _logBox;
        private readonly Label _statusLabel;
        private readonly PatchMeta _meta;

        public MainForm()
        {
            try
            {
                _meta = Program.LoadEmbeddedPayload().Meta;
            }
            catch
            {
                _meta = new PatchMeta();
            }

            string verText = (_meta.curAsarVersion > 0 && _meta.appVersion > 0)
                ? (" (ASAR v" + _meta.curAsarVersion + " / App v" + _meta.appVersion + ")")
                : "";

            Text = "ATK HUB — Установщик русской локализации" + verText;
            ClientSize = new Size(560, 365);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);

            var titleLbl = new Label
            {
                Text = "Улучшенный русский перевод ATK HUB" + verText,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                Location = new Point(16, 14),
                AutoSize = true
            };

            var pathLbl = new Label
            {
                Text = "Папка установки ATK HUB:",
                Location = new Point(16, 48),
                AutoSize = true
            };

            _pathBox = new TextBox
            {
                Location = new Point(16, 70),
                Size = new Size(432, 25),
                Text = DetectAtkHubDir()
            };
            _pathBox.TextChanged += (s, e) => UpdateButtonsState();

            _browseBtn = new Button
            {
                Text = "Обзор...",
                Location = new Point(456, 68),
                Size = new Size(88, 27)
            };
            _browseBtn.Click += OnBrowse;

            _launchCheck = new CheckBox
            {
                Text = "Запустить ATK HUB после завершения",
                Location = new Point(16, 105),
                Checked = true,
                AutoSize = true
            };

            _installBtn = new Button
            {
                Text = "Установить русификацию",
                Location = new Point(16, 138),
                Size = new Size(256, 36),
                BackColor = Color.FromArgb(0, 120, 215),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _installBtn.FlatAppearance.BorderSize = 0;
            _installBtn.Click += async (s, e) => await RunActionAsync(isRestore: false);

            _restoreBtn = new Button
            {
                Text = "Восстановить оригинал",
                Location = new Point(288, 138),
                Size = new Size(256, 36)
            };
            _restoreBtn.Click += async (s, e) => await RunActionAsync(isRestore: true);

            _logBox = new TextBox
            {
                Location = new Point(16, 186),
                Size = new Size(528, 138),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.White
            };

            _statusLabel = new Label
            {
                Location = new Point(16, 333),
                Size = new Size(528, 22),
                Text = "Готово к установке."
            };

            Controls.AddRange(new Control[]
            {
                titleLbl, pathLbl, _pathBox, _browseBtn, _launchCheck,
                _installBtn, _restoreBtn, _logBox, _statusLabel
            });

            UpdateButtonsState();
        }

        private static string DetectAtkHubDir()
        {
            string[] candidates =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ATK HUB"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "ATK HUB"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ATK HUB")
            };
            foreach (string c in candidates)
            {
                if (File.Exists(Path.Combine(c, "resources", "main", "app.asar")))
                    return c;
            }
            return candidates[0];
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Выберите папку установки ATK HUB (где находится ATK HUB.exe)";
                dlg.SelectedPath = _pathBox.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    _pathBox.Text = dlg.SelectedPath;
            }
        }

        private void UpdateButtonsState()
        {
            string dir = _pathBox.Text.Trim();
            string mainAsar = Path.Combine(dir, "resources", "main", "app.asar");
            string shellAsar = Path.Combine(dir, "resources", "app.asar");
            bool hasAsar = File.Exists(mainAsar);
            bool hasAnyBak = File.Exists(mainAsar + ".bak") || File.Exists(shellAsar + ".bak");

            _installBtn.Enabled = hasAsar;
            _restoreBtn.Enabled = hasAnyBak;

            if (!hasAsar)
            {
                _statusLabel.Text = "Файл resources\\main\\app.asar не найден в указанной папке.";
                return;
            }

            int instAsarVer, instAppVer;
            string verNote = "";
            if (Program.ReadAppEnv(dir, out instAsarVer, out instAppVer))
            {
                if (_meta.curAsarVersion > 0 && (instAsarVer != _meta.curAsarVersion || instAppVer != _meta.appVersion))
                    verNote = " (версия ATK HUB: ASAR v" + instAsarVer + " / App v" + instAppVer + " — не совпадает с патчем!)";
                else
                    verNote = " (ASAR v" + instAsarVer + " / App v" + instAppVer + ")";
            }

            if (hasAnyBak)
                _statusLabel.Text = "Найдена резервная копия" + verNote;
            else
                _statusLabel.Text = "Готово к установке" + verNote;
        }

        private void AppendLog(string line)
        {
            if (InvokeRequired)
            {
                BeginInvoke((Action)(() => AppendLog(line)));
                return;
            }
            _logBox.AppendText(line + Environment.NewLine);
        }

        private static string ReadBakMeta(string bakMetaPath)
        {
            if (!File.Exists(bakMetaPath)) return null;
            try { return File.ReadAllText(bakMetaPath, Encoding.UTF8).Trim(); }
            catch { return null; }
        }

        private static void StopAtkHub(Action<string> log)
        {
            log("Останавливаем процессы ATK HUB...");
            foreach (var p in Process.GetProcessesByName("ATK HUB"))
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(3000);
                }
                catch { }
            }
            System.Threading.Thread.Sleep(600);
        }

        private async Task RunActionAsync(bool isRestore)
        {
            string dir = _pathBox.Text.Trim();
            string mainAsar = Path.Combine(dir, "resources", "main", "app.asar");
            string mainBak = mainAsar + ".bak";
            string mainBakMeta = mainBak + ".meta";
            string shellAsar = Path.Combine(dir, "resources", "app.asar");
            string shellBak = shellAsar + ".bak";
            string shellBakMeta = shellBak + ".meta";
            string exePath = Path.Combine(dir, "ATK HUB.exe");
            bool launchAfter = _launchCheck.Checked;

            _installBtn.Enabled = false;
            _restoreBtn.Enabled = false;
            _browseBtn.Enabled = false;
            _pathBox.Enabled = false;
            _logBox.Clear();

            try
            {
                _statusLabel.Text = isRestore ? "Восстановление оригинала..." : "Установка русификации...";
                await Task.Run(() =>
                {
                    int instAsarVer, instAppVer;
                    bool hasEnv = Program.ReadAppEnv(dir, out instAsarVer, out instAppVer);
                    string envTag = hasEnv ? (instAsarVer + ":" + instAppVer) : "unknown";

                    if (!isRestore)
                    {
                        var payload = Program.LoadEmbeddedPayload();
                        var meta = payload.Meta;
                        List<string> missing;
                        var mainMap = Program.BuildShellPatchMap(payload.MainPatches);
                        var allMainTargets = new List<string>(payload.MainReplacements.Keys);
                        foreach (var k in mainMap.Keys)
                        {
                            if (!payload.MainReplacements.ContainsKey(k)) allMainTargets.Add(k);
                        }
                        if (!AsarPatcher.HasAllEntries(mainAsar, allMainTargets, out missing))
                        {
                            throw new InvalidOperationException(
                                "Установленная версия ATK HUB не совпадает с версией русификатора.\n" +
                                "Не найдены файлы: " + string.Join(", ", missing) +
                                (hasEnv ? ("\nУстановлено: ASAR v" + instAsarVer + " / App v" + instAppVer) : "") +
                                (meta.curAsarVersion > 0 ? ("\nОжидалось: ASAR v" + meta.curAsarVersion + " / App v" + meta.appVersion) : "")
                            );
                        }

                        var shellMap = Program.BuildShellPatchMap(payload.ShellPatches);
                        bool doShell = shellMap.Count > 0 && File.Exists(shellAsar);
                        if (doShell)
                        {
                            List<string> shellMissing;
                            if (!AsarPatcher.HasAllEntries(shellAsar, shellMap.Keys, out shellMissing))
                            {
                                throw new InvalidOperationException(
                                    "В resources\\app.asar не найдены ожидаемые файлы трея/уведомлений: " + string.Join(", ", shellMissing)
                                );
                            }
                        }

                        StopAtkHub(AppendLog);

                        // 1. Patch resources\main\app.asar
                        var currentHashes = AsarPatcher.ReadEntryHashes(mainAsar, payload.MainReplacements.Keys);
                        bool mainTextPatched = mainMap.Count == 0 || AsarPatcher.AreTextPatchesAlreadyApplied(mainAsar, mainMap);
                        bool mainAlreadyPatched = AsarPatcher.MatchesHashes(currentHashes, meta.patchedHashes) && mainTextPatched;
                        bool mainBakSameEnv = false;
                        bool mainBakValid = false;
                        if (File.Exists(mainBak))
                        {
                            List<string> bakMissing;
                            bool bakHasEntries = AsarPatcher.HasAllEntries(mainBak, allMainTargets, out bakMissing);
                            string savedTag = ReadBakMeta(mainBakMeta);
                            mainBakSameEnv = bakHasEntries && hasEnv && savedTag == envTag;
                            mainBakValid = bakHasEntries && (savedTag == null || !hasEnv || savedTag == envTag);
                        }

                        string mainSource;
                        if (mainBakSameEnv || (mainAlreadyPatched && mainBakValid))
                        {
                            AppendLog("Используем резервную копию основного интерфейса: " + mainBak);
                            mainSource = mainBak;
                        }
                        else if (!mainAlreadyPatched)
                        {
                            AppendLog(File.Exists(mainBak)
                                ? "Обновляем резервную копию основного интерфейса: " + mainBak
                                : "Создаём резервную копию основного интерфейса: " + mainBak);
                            File.Copy(mainAsar, mainBak, true);
                            if (hasEnv) File.WriteAllText(mainBakMeta, envTag, new UTF8Encoding(false));
                            mainSource = mainBak;
                        }
                        else
                        {
                            mainSource = mainAsar;
                        }

                        AppendLog("Обновляем resources\\main\\app.asar...");
                        AsarPatcher.PatchFile(mainSource, mainAsar, payload.MainReplacements, mainMap, AppendLog);

                        // 2. Patch resources\app.asar (tray tooltip, taskbar battery, dialogs & fallback notifications)
                        if (doShell)
                        {
                            bool shellAlreadyPatched = AsarPatcher.AreTextPatchesAlreadyApplied(shellAsar, shellMap);
                            bool shellBakSameEnv = false;
                            bool shellBakValid = false;
                            if (File.Exists(shellBak))
                            {
                                List<string> sMissing;
                                bool sHasEntries = AsarPatcher.HasAllEntries(shellBak, shellMap.Keys, out sMissing);
                                string savedTag = ReadBakMeta(shellBakMeta);
                                shellBakSameEnv = sHasEntries && hasEnv && savedTag == envTag;
                                shellBakValid = sHasEntries && (savedTag == null || !hasEnv || savedTag == envTag);
                            }

                            string shellSource;
                            if (shellBakSameEnv || (shellAlreadyPatched && shellBakValid))
                            {
                                AppendLog("Используем резервную копию оболочки (трей): " + shellBak);
                                shellSource = shellBak;
                            }
                            else if (!shellAlreadyPatched)
                            {
                                AppendLog(File.Exists(shellBak)
                                    ? "Обновляем резервную копию оболочки (трей): " + shellBak
                                    : "Создаём резервную копию оболочки (трей): " + shellBak);
                                File.Copy(shellAsar, shellBak, true);
                                if (hasEnv) File.WriteAllText(shellBakMeta, envTag, new UTF8Encoding(false));
                                shellSource = shellBak;
                            }
                            else
                            {
                                shellSource = shellAsar;
                            }

                            AppendLog("Обновляем resources\\app.asar (трей, диалоги и уведомления)...");
                            AsarPatcher.PatchFile(shellSource, shellAsar, new Dictionary<string, byte[]>(StringComparer.Ordinal), shellMap, AppendLog);
                        }

                        AppendLog("Локализация интерфейса и трея успешно установлена!");
                    }
                    else
                    {
                        bool hasMainBak = File.Exists(mainBak);
                        bool hasShellBak = File.Exists(shellBak);
                        if (!hasMainBak && !hasShellBak)
                            throw new FileNotFoundException("Резервные копии не найдены.");

                        if (hasMainBak)
                        {
                            string savedTag = ReadBakMeta(mainBakMeta);
                            if (hasEnv && savedTag != null && savedTag != envTag)
                                throw new InvalidOperationException(
                                    "Резервная копия main\\app.asar.bak (" + savedTag + ") относится к другой версии ATK HUB (" + envTag + "). Откат отменён."
                                );
                        }
                        if (hasShellBak)
                        {
                            string savedTag = ReadBakMeta(shellBakMeta);
                            if (hasEnv && savedTag != null && savedTag != envTag)
                                throw new InvalidOperationException(
                                    "Резервная копия app.asar.bak (" + savedTag + ") относится к другой версии ATK HUB (" + envTag + "). Откат отменён."
                                );
                        }

                        StopAtkHub(AppendLog);

                        if (hasMainBak)
                        {
                            AppendLog("Восстанавливаем resources\\main\\app.asar...");
                            File.Copy(mainBak, mainAsar, true);
                        }
                        if (hasShellBak)
                        {
                            AppendLog("Восстанавливаем resources\\app.asar...");
                            File.Copy(shellBak, shellAsar, true);
                        }
                        AppendLog("Оригинальная локализация восстановлена.");
                    }

                    if (launchAfter && File.Exists(exePath))
                    {
                        AppendLog("Запускаем ATK HUB...");
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "explorer.exe",
                            Arguments = "\"" + exePath + "\"",
                            UseShellExecute = true
                        });
                    }
                });

                _statusLabel.Text = isRestore ? "Оригинал восстановлен." : "Готово! Русификация установлена.";
                MessageBox.Show(
                    this,
                    isRestore
                        ? "Оригинальная локализация ATK HUB успешно восстановлена."
                        : "Русская локализация ATK HUB (включая трей и уведомления о батарее) успешно установлена!",
                    "ATK HUB — Готово",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information
                );
            }
            catch (Exception ex)
            {
                AppendLog("ОШИБКА: " + ex.Message);
                _statusLabel.Text = "Ошибка выполнения операции.";
                MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _browseBtn.Enabled = true;
                _pathBox.Enabled = true;
                UpdateButtonsState();
            }
        }
    }
}
