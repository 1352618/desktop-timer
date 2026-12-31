using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DesktopTimer
{
    /// <summary>
    /// 设置持久化（后端所有，key=value UTF-8 纯文本）。
    /// v1.0.1 提供可用参考实现：文件缺失/损坏静默回退默认值，写入使用临时文件原子替换。
    /// </summary>
    public sealed class SettingsStore
    {
        private readonly string _path;
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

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
            _values.Clear();
            try
            {
                if (!File.Exists(_path)) return;
                string[] lines = File.ReadAllLines(_path, Encoding.UTF8);
                foreach (string raw in lines)
                {
                    if (string.IsNullOrWhiteSpace(raw) || raw.TrimStart().StartsWith("#")) continue;
                    int idx = raw.IndexOf('=');
                    if (idx <= 0) continue;
                    string key = raw.Substring(0, idx).Trim();
                    string val = raw.Substring(idx + 1);
                    if (key.Length > 0) _values[key] = val;
                }
            }
            catch
            {
                // 损坏或不可读：静默回退默认值
            }
        }

        public string Get(string key, string defaultValue)
        {
            string v;
            return _values.TryGetValue(key, out v) ? v : defaultValue;
        }

        public void Set(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            _values[key] = value ?? "";
            Save();
        }

        public void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmp = _path + ".tmp";
                using (StreamWriter writer = new StreamWriter(tmp, false, new UTF8Encoding(false)))
                {
                    writer.WriteLine("# DesktopTimer settings");
                    foreach (KeyValuePair<string, string> kv in _values)
                    {
                        string safeVal = (kv.Value ?? "").Replace("\r", " ").Replace("\n", " ");
                        writer.WriteLine(kv.Key + "=" + safeVal);
                    }
                }
                File.Copy(tmp, _path, true);
                File.Delete(tmp);
            }
            catch
            {
                // 持久化失败不影响计时功能
            }
        }
    }
}
