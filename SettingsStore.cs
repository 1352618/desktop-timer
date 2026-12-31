using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DesktopTimer
{
    /// <summary>
    /// 设置持久化（v1.1.0 加固版，feat/timing-core）。
    /// key=value 文本，UTF-8 无 BOM；Set 立即通过临时文件 + File.Replace/Move 原子落盘；
    /// 文件缺失/损坏/乱码/只读/目录不可写/路径非法等一律静默回退，绝不向外抛异常。
    /// </summary>
    public sealed class SettingsStore
    {
        private const int MaxKeyLength = 256;

        private readonly string _path;
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _sync = new object();

        public static string DefaultPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopTimer", "settings.ini"); }
        }

        public SettingsStore() : this(DefaultPath) { }

        public SettingsStore(string path)
        {
            _path = path;
            Load();
        }

        public void Load()
        {
            lock (_sync)
            {
                _values.Clear();
                try
                {
                    if (string.IsNullOrEmpty(_path)) return;
                    if (!File.Exists(_path)) return;

                    string[] lines = File.ReadAllLines(_path, Encoding.UTF8);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string raw = lines[i];
                        if (raw == null) continue;
                        string trimmed = raw.Trim();
                        if (trimmed.Length == 0) continue;
                        if (trimmed.StartsWith("#", StringComparison.Ordinal) || trimmed.StartsWith(";")) continue;

                        int idx = raw.IndexOf('=');
                        if (idx <= 0) continue;

                        string key = NormalizeKey(raw.Substring(0, idx));
                        if (!IsValidNormalizedKey(key)) continue;

                        string val = SanitizeValue(raw.Substring(idx + 1));
                        _values[key] = val;
                    }
                }
                catch
                {
                    // 损坏或不可读：静默回退默认值（Get 对未读到的键返回 defaultValue）
                }
            }
        }

        public string Get(string key, string defaultValue)
        {
            if (string.IsNullOrEmpty(key)) return defaultValue;
            string k = key.Trim();
            if (k.Length == 0) return defaultValue;
            lock (_sync)
            {
                string v;
                return _values.TryGetValue(k, out v) ? v : defaultValue;
            }
        }

        public bool GetBool(string key, bool defaultValue)
        {
            string raw = Get(key, null);
            if (raw == null) return defaultValue;
            string s = raw.Trim();
            bool b;
            if (bool.TryParse(s, out b)) return b;
            if (s == "1" || string.Equals(s, "yes", StringComparison.OrdinalIgnoreCase)) return true;
            if (s == "0" || string.Equals(s, "no", StringComparison.OrdinalIgnoreCase)) return false;
            return defaultValue;
        }

        public int GetInt(string key, int defaultValue, int min, int max)
        {
            if (min > max)
            {
                int tmp = min;
                min = max;
                max = tmp;
            }
            string raw = Get(key, null);
            if (raw == null) return defaultValue;
            int n;
            if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return defaultValue;
            if (n < min) return min;
            if (n > max) return max;
            return n;
        }

        public int GetInt(string key, int defaultValue)
        {
            return GetInt(key, defaultValue, int.MinValue, int.MaxValue);
        }

        public void Set(string key, string value)
        {
            string k = NormalizeKey(key);
            if (!IsValidNormalizedKey(k)) return;
            string safeVal = SanitizeValue(value);
            lock (_sync)
            {
                _values[k] = safeVal;
                SaveCore(); // Set 立即原子落盘
            }
        }

        public void Save()
        {
            lock (_sync)
            {
                SaveCore();
            }
        }

        private static string NormalizeKey(string key)
        {
            if (key == null) return "";
            string k = key.Trim();
            if (k.Length > 0 && k[0] == '\uFEFF') k = k.TrimStart('\uFEFF').Trim();
            return k;
        }

        private static bool IsValidNormalizedKey(string k)
        {
            if (string.IsNullOrEmpty(k) || k.Length > MaxKeyLength) return false;
            return k.IndexOf('=') < 0 && k.IndexOf('\r') < 0 && k.IndexOf('\n') < 0 && k.IndexOf('\0') < 0;
        }

        private static string SanitizeValue(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            return value.Replace("\r", " ").Replace("\n", " ").Replace("\0", "");
        }

        private void SaveCore()
        {
            try
            {
                if (string.IsNullOrEmpty(_path)) return;
                string fullPath = Path.GetFullPath(_path);
                string dir = Path.GetDirectoryName(fullPath);
                if (string.IsNullOrEmpty(dir)) return;

                Directory.CreateDirectory(dir);

                string tmp = Path.Combine(dir, Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (StreamWriter writer = new StreamWriter(tmp, false, new UTF8Encoding(false)))
                    {
                        writer.WriteLine("# DesktopTimer settings");
                        foreach (KeyValuePair<string, string> kv in _values)
                        {
                            writer.WriteLine(kv.Key + "=" + SanitizeValue(kv.Value));
                        }
                        writer.Flush();
                    }

                    if (File.Exists(fullPath))
                    {
                        bool replaced = false;
                        try
                        {
                            File.Replace(tmp, fullPath, null);
                            replaced = true;
                        }
                        catch (PlatformNotSupportedException)
                        {
                            // 极少数非 NTFS/不支持平台回退覆盖写
                        }
                        catch (IOException)
                        {
                            // 目标瞬时不可用或句柄占用时回退覆盖写（只读等 UnauthorizedAccessException 直接交给外层静默处理）
                        }

                        if (!replaced && File.Exists(tmp))
                        {
                            File.Copy(tmp, fullPath, true);
                        }
                    }
                    else
                    {
                        try
                        {
                            File.Move(tmp, fullPath);
                        }
                        catch (IOException)
                        {
                            if (File.Exists(tmp)) File.Copy(tmp, fullPath, true);
                        }
                    }
                }
                finally
                {
                    try
                    {
                        if (File.Exists(tmp)) File.Delete(tmp);
                    }
                    catch { }
                }
            }
            catch
            {
                // 持久化失败（只读/无权限/非法路径等）不影响计时功能，静默忽略
            }
        }
    }
}
