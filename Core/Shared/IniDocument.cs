using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ToWRearmedEditor
{
    /// <summary>
    /// One key/value line inside a section of a game INI file.
    /// The character offsets let us rewrite only the value and keep all other bytes intact.
    /// </summary>
    public sealed class IniEntry
    {
        public IniDocument Document;
        public string Section;
        public string Key;
        public string Value;
        public int LineStart;
        public int KeyStart;
        public int ValueStart;
        public int ValueEnd;

        public string FileName
        {
            get { return Path.GetFileName(Document.FilePath); }
        }
    }

    public sealed class IniChange
    {
        public IniEntry Entry;
        public string NewValue;

        public IniChange(IniEntry entry, string newValue)
        {
            Entry = entry;
            NewValue = newValue;
        }
    }

    public sealed class IniSectionInfo
    {
        public string Name;
        public int HeaderLineStart;
        public int HeaderLineEnd;
        public int ContentEnd;
    }

    /// <summary>
    /// A line-preserving view over an INI file. Only the value part of an existing line is
    /// ever replaced, so comments, tabs, line endings and encodings survive a save.
    /// </summary>
    public sealed class IniDocument
    {
        public string FilePath;
        public Encoding Encoding;
        public byte[] Bom;
        public string Text;
        public string OriginalText;
        public List<IniEntry> Entries = new List<IniEntry>();
        private readonly List<IniSectionInfo> sections = new List<IniSectionInfo>();
        private readonly HashSet<string> sectionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool IsDirty
        {
            get { return !string.Equals(Text, OriginalText, StringComparison.Ordinal); }
        }

        public static IniDocument Load(string path)
        {
            IniDocument doc = new IniDocument();
            doc.FilePath = path;
            TextFileData data = TextFile.Read(path);
            doc.Encoding = data.Encoding;
            doc.Bom = data.Bom;
            doc.Text = data.Text;
            doc.OriginalText = data.Text;
            doc.Parse();
            return doc;
        }

        public void Parse()
        {
            Entries.Clear();
            sections.Clear();
            sectionNames.Clear();
            string text = Text ?? string.Empty;
            string section = null;
            IniSectionInfo currentSection = null;
            int i = 0;
            while (i < text.Length)
            {
                int lineStart = i;
                int newline = text.IndexOf('\n', i);
                int lineEnd = newline < 0 ? text.Length : newline + 1;
                int contentEnd = newline < 0 ? text.Length : newline;
                if (contentEnd > lineStart && text[contentEnd - 1] == '\r') contentEnd--;

                int trimStart = lineStart;
                while (trimStart < contentEnd && char.IsWhiteSpace(text[trimStart])) trimStart++;
                int trimEnd = contentEnd;
                while (trimEnd > trimStart && char.IsWhiteSpace(text[trimEnd - 1])) trimEnd--;

                if (trimEnd - trimStart >= 2 && text[trimStart] == '[')
                {
                    int close = text.IndexOf(']', trimStart + 1, trimEnd - trimStart - 1);
                    if (close > trimStart)
                    {
                        int secStart = trimStart + 1;
                        int secEnd = close;
                        while (secStart < secEnd && char.IsWhiteSpace(text[secStart])) secStart++;
                        while (secEnd > secStart && char.IsWhiteSpace(text[secEnd - 1])) secEnd--;
                        section = text.Substring(secStart, secEnd - secStart);

                        if (currentSection != null) currentSection.ContentEnd = lineStart;
                        currentSection = new IniSectionInfo();
                        currentSection.Name = section;
                        currentSection.HeaderLineStart = lineStart;
                        currentSection.HeaderLineEnd = lineEnd;
                        currentSection.ContentEnd = text.Length;
                        sections.Add(currentSection);
                        sectionNames.Add(section);
                    }
                }
                else if (section != null && trimEnd > trimStart &&
                         text[trimStart] != ';' && text[trimStart] != '#' &&
                         !(text[trimStart] == '/' && trimStart + 1 < trimEnd && text[trimStart + 1] == '/'))
                {
                    int keyStart = trimStart;
                    int p = keyStart;
                    while (p < contentEnd && !char.IsWhiteSpace(text[p]) && text[p] != '=') p++;
                    if (p > keyStart)
                    {
                        string key = text.Substring(keyStart, p - keyStart);
                        int valueStart = p;
                        while (valueStart < contentEnd && (text[valueStart] == ' ' || text[valueStart] == '\t'))
                            valueStart++;
                        // Some INI dialects use "Key = value" or "Key=value".
                        if (valueStart < contentEnd && text[valueStart] == '=')
                        {
                            valueStart++;
                            while (valueStart < contentEnd &&
                                   (text[valueStart] == ' ' || text[valueStart] == '\t'))
                                valueStart++;
                        }
                        // SectFile strips //, ; and # comments before reading a value.
                        // Keep that split so the editor shows the value the game uses,
                        // and so a write preserves any trailing comment text.
                        int commentStart = FindCommentStart(text, valueStart, contentEnd);
                        int valueEnd = commentStart >= 0 ? commentStart : contentEnd;
                        while (valueEnd > valueStart &&
                               (text[valueEnd - 1] == ' ' || text[valueEnd - 1] == '\t'))
                            valueEnd--;

                        IniEntry entry = new IniEntry();
                        entry.Document = this;
                        entry.Section = section;
                        entry.Key = key;
                        entry.Value = text.Substring(valueStart, valueEnd - valueStart);
                        entry.LineStart = lineStart;
                        entry.KeyStart = keyStart;
                        entry.ValueStart = valueStart;
                        entry.ValueEnd = valueEnd;
                        Entries.Add(entry);
                    }
                }

                if (newline < 0) break;
                i = newline + 1;
            }
        }

        private static int FindCommentStart(string text, int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                char c = text[i];
                if (c == '#' || c == ';') return i;
                if (c == '/' && i + 1 < end && text[i + 1] == '/') return i;
            }
            return -1;
        }

        /// <summary>
        /// All section headers in file order, including sections that currently have no keys.
        /// </summary>
        public List<IniSectionInfo> GetSections()
        {
            return new List<IniSectionInfo>(sections);
        }

        public List<string> GetSectionNames()
        {
            List<string> names = new List<string>(sections.Count);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < sections.Count; i++)
            {
                if (seen.Add(sections[i].Name)) names.Add(sections[i].Name);
            }
            return names;
        }

        public bool HasSection(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return sectionNames.Contains(name);
        }

        public bool HasKey(string section, string key)
        {
            if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < Entries.Count; i++)
            {
                IniEntry entry = Entries[i];
                if (string.Equals(entry.Section, section, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsValidSectionName(string name, out string error)
        {
            error = null;
            string value = (name ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                error = "区段名不能为空。";
                return false;
            }
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '[' || c == ']' || c == ';' || c == '#' || char.IsControl(c) ||
                    (c == '/' && i + 1 < value.Length && value[i + 1] == '/'))
                {
                    error = "区段名不能包含方括号、换行、制表符或注释符号（; # //）。";
                    return false;
                }
            }
            return true;
        }

        public static bool IsValidKeyName(string key, out string error)
        {
            error = null;
            string value = (key ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                error = "键名不能为空。";
                return false;
            }
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (char.IsWhiteSpace(c) || char.IsControl(c) || c == '=' || c == '[' || c == ']' ||
                    c == ';' || c == '#' ||
                    (c == '/' && i + 1 < value.Length && value[i + 1] == '/'))
                {
                    error = "键名不能包含空白、等号、方括号或注释符号（; # //）。";
                    return false;
                }
            }
            return true;
        }

        public static bool IsValidNewValue(string value, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(value)) return true;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\r' || c == '\n')
                {
                    error = "值不能包含换行。";
                    return false;
                }
                if (c == ';' || c == '#' ||
                    (c == '/' && i + 1 < value.Length && value[i + 1] == '/'))
                {
                    error = "值不能包含注释符号（; # //）；游戏会把后面的内容当注释。";
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Adds a new, empty section at the end of the file. The change is only in memory;
        /// Save writes it to disk (after a backup).
        /// </summary>
        public void AddSection(string name)
        {
            string clean = (name ?? string.Empty).Trim();
            string error;
            if (!IsValidSectionName(clean, out error)) throw new ArgumentException(error);
            if (HasSection(clean)) throw new InvalidOperationException("区段已存在: " + clean);

            string newline = DetectNewline(Text);
            StringBuilder builder = new StringBuilder(Text ?? string.Empty);
            if (builder.Length > 0)
            {
                if (builder[builder.Length - 1] != '\n') builder.Append(newline);
                if (!builder.ToString().EndsWith(newline + newline, StringComparison.Ordinal))
                    builder.Append(newline);
            }
            builder.Append('[').Append(clean).Append(']').Append(newline);
            Text = builder.ToString();
            Parse();
        }

        public bool RemoveSection(string name)
        {
            string clean = (name ?? string.Empty).Trim();
            if (clean.Length == 0) return false;
            IniSectionInfo target = null;
            for (int i = 0; i < sections.Count; i++)
            {
                if (string.Equals(sections[i].Name, clean, StringComparison.OrdinalIgnoreCase))
                {
                    target = sections[i];
                    break;
                }
            }
            if (target == null) return false;

            string newline = DetectNewline(Text);
            string updated = Text.Remove(target.HeaderLineStart, target.ContentEnd - target.HeaderLineStart);
            if (target.ContentEnd >= Text.Length && updated.Length > 0)
            {
                updated = updated.TrimEnd('\r', '\n') + newline;
            }
            Text = updated;
            Parse();
            return true;
        }

        public void SetOrAddKey(string section, string key, string value)
        {
            string cleanValue = (value ?? string.Empty).Trim();
            for (int i = 0; i < Entries.Count; i++)
            {
                IniEntry entry = Entries[i];
                if (string.Equals(entry.Section, section, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    ApplyChanges(new IniChange[] { new IniChange(entry, cleanValue) });
                    return;
                }
            }
            if (!HasSection(section)) AddSection(section);
            AddKey(section, key, cleanValue);
        }

        /// <summary>
        /// Adds a key at the end of an existing section (or after the header of an empty one).
        /// </summary>
        public void AddKey(string section, string key, string value)
        {
            string cleanSection = (section ?? string.Empty).Trim();
            string cleanKey = (key ?? string.Empty).Trim();
            string cleanValue = (value ?? string.Empty).Trim();
            string error;
            if (!IsValidSectionName(cleanSection, out error)) throw new ArgumentException(error);
            if (!IsValidKeyName(cleanKey, out error)) throw new ArgumentException(error);
            if (!IsValidNewValue(cleanValue, out error)) throw new ArgumentException(error);

            List<IniSectionInfo> sections = GetSections();
            IniSectionInfo target = null;
            int matches = 0;
            for (int i = 0; i < sections.Count; i++)
            {
                if (string.Equals(sections[i].Name, cleanSection, StringComparison.OrdinalIgnoreCase))
                {
                    target = sections[i];
                    matches++;
                }
            }
            if (matches == 0) throw new InvalidOperationException("找不到区段: " + cleanSection);
            if (matches > 1)
                throw new InvalidOperationException("文件里有多个同名区段 [" + cleanSection + "]，无法自动确定插入位置。");

            IniEntry lastEntry = null;
            for (int i = 0; i < Entries.Count; i++)
            {
                IniEntry entry = Entries[i];
                if (entry.LineStart < target.HeaderLineEnd || entry.LineStart >= target.ContentEnd) continue;
                if (string.Equals(entry.Key, cleanKey, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("该区段已经有这个键: " + cleanKey);
                if (lastEntry == null || entry.LineStart > lastEntry.LineStart) lastEntry = entry;
            }

            int insertAt;
            bool needsLeadingNewline;
            if (lastEntry != null)
            {
                int newline = Text.IndexOf('\n', lastEntry.LineStart);
                if (newline >= 0)
                {
                    insertAt = newline + 1;
                    needsLeadingNewline = false;
                }
                else
                {
                    insertAt = Text.Length;
                    needsLeadingNewline = true;
                }
            }
            else
            {
                int newline = Text.IndexOf('\n', target.HeaderLineStart);
                if (newline >= 0)
                {
                    insertAt = newline + 1;
                    needsLeadingNewline = false;
                }
                else
                {
                    insertAt = Text.Length;
                    needsLeadingNewline = true;
                }
            }

            string newlineText = DetectNewline(Text);
            StringBuilder line = new StringBuilder();
            if (needsLeadingNewline) line.Append(newlineText);
            line.Append(cleanKey);
            if (cleanValue.Length > 0) line.Append('\t').Append(cleanValue);
            line.Append(newlineText);
            Text = Text.Insert(insertAt, line.ToString());
            Parse();
        }

        private static string DetectNewline(string text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                for (int i = 0; i < text.Length; i++)
                {
                    if (text[i] != '\n') continue;
                    return i > 0 && text[i - 1] == '\r' ? "\r\n" : "\n";
                }
            }
            return "\r\n";
        }

        /// <summary>
        /// Applies several edits at once. Offsets are processed back-to-front so the
        /// earlier offsets stay valid.
        /// </summary>
        public void ApplyChanges(IList<IniChange> changes)
        {
            if (changes == null || changes.Count == 0) return;
            List<IniChange> sorted = new List<IniChange>();
            HashSet<IniEntry> seen = new HashSet<IniEntry>();
            for (int i = 0; i < changes.Count; i++)
            {
                IniChange c = changes[i];
                if (c == null || c.Entry == null) continue;
                if (!object.ReferenceEquals(c.Entry.Document, this))
                    throw new InvalidOperationException("Entry belongs to another file.");
                if (!seen.Add(c.Entry))
                    throw new InvalidOperationException("The same INI entry was edited twice.");
                sorted.Add(c);
            }
            sorted.Sort(delegate(IniChange a, IniChange b)
            {
                return b.Entry.ValueStart.CompareTo(a.Entry.ValueStart);
            });

            StringBuilder builder = new StringBuilder(Text);
            for (int i = 0; i < sorted.Count; i++)
            {
                IniChange c = sorted[i];
                string value = c.NewValue ?? string.Empty;
                builder.Remove(c.Entry.ValueStart, c.Entry.ValueEnd - c.Entry.ValueStart);
                builder.Insert(c.Entry.ValueStart, value);
            }
            Text = builder.ToString();
            Parse();
        }

        public void Save(string sessionDir, BackupManager backups, string gameRoot)
        {
            SaveTo(FilePath, sessionDir, backups, gameRoot);
        }

        public void SaveTo(string targetPath, string sessionDir, BackupManager backups, string backupRoot)
        {
            if (string.IsNullOrEmpty(targetPath)) targetPath = FilePath;
            if (File.Exists(targetPath) && backups != null && !string.IsNullOrEmpty(sessionDir))
                backups.BackupFile(sessionDir, backupRoot, targetPath);

            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            TextFile.Write(targetPath, Text, Encoding, Bom);
            FilePath = targetPath;
            OriginalText = Text;
        }
    }
}
