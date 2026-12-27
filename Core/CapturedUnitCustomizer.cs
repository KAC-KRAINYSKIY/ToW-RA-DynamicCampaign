using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ToWRearmedEditor;

namespace ToWDynamicCampaign
{
    public sealed class CapturedOverrideResult
    {
        public string CrewSetName;
        public string VehicleSkinName;
    }

    /// <summary>
    /// Generates copy-on-write Mod overrides for captured enemy vehicles/guns so ToW:RA natively:
    ///   1. Sets [CrewSet_DC_&lt;FAC&gt;] with explicit Country = Rus/Ger so ACUnit.getCrewCountry()
    ///      matches player crewmen -> preserves ALL crew, kills, XP, ranks, medals in reservs.sav
    ///      AND makes the unit appear in the post-battle Staff Skills (MY ARMY) screen!
    ///   2. Switches vehicle paint &amp; national markings via [Skin_DC_&lt;FAC&gt;_Summer] (tinted .mat
    ///      wrappers using ColorScale with zero DDS duplication), [Division_DC_&lt;FAC&gt;] (swapping
    ///      German crosses/digits/WH plates for Soviet Red Stars &amp; white digits, or vice-versa),
    ///      and [VehicleSkin_DC_&lt;FAC&gt;_Summer/Winter] selected via &lt;VehicleSkin&gt; in Mission.xml.
    /// </summary>
    public static class CapturedUnitCustomizer
    {
        private static readonly Encoding Cp1251 = Encoding.GetEncoding(1251);

        public static CapturedOverrideResult EnsureOverrides(
            string modRoot,
            string gameRoot,
            string fullName,
            bool isWinterMap,
            FactionConfig playerFaction,
            UnitCatalog catalog)
        {
            return EnsureOverrides(modRoot, gameRoot, string.Empty, fullName, isWinterMap, playerFaction, catalog);
        }

        public static CapturedOverrideResult EnsureOverrides(
            string modRoot,
            string gameRoot,
            string overlayModName,
            string fullName,
            bool isWinterMap,
            FactionConfig playerFaction,
            UnitCatalog catalog)
        {
            CapturedOverrideResult res = new CapturedOverrideResult();
            if (string.IsNullOrEmpty(modRoot) || playerFaction == null || catalog == null) return res;
            UnitCatalogEntry info = catalog.Find(fullName);
            if (info == null || string.IsNullOrEmpty(info.RelativeFolder)) return res;
            if (string.IsNullOrEmpty(info.PartsIniPath) || !File.Exists(info.PartsIniPath)) return res;

            string ctryUpper = playerFaction.CountryCode.ToUpperInvariant();
            string ctryTitle = TitleCountry(playerFaction.CountryCode);
            string csName = "DC_" + ctryUpper;

            // 1. Paint & national markings override in 3dobj\<MeshFolder>\skins.ini + tinted .mat wrappers
            string summerSkinTarget = null;
            string winterSkinTarget = null;
            string divName = "DC_" + ctryUpper;
            bool hasPaint = EnsureSkinsIniOverride(
                modRoot, gameRoot, overlayModName, info, playerFaction.CountryCode, divName,
                out summerSkinTarget, out winterSkinTarget);

            // 2. Build [CrewSet_DC_<FAC>] (WITH explicit Country!) and [VehicleSkin_DC_<FAC>_Summer/Winter]
            bool isOpenGun = string.Equals(info.Classification, "artillery", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(info.Classification, "howitzer", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(info.Classification, "mortar", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(info.Classification, "hmg", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(info.Classification, "flak", StringComparison.OrdinalIgnoreCase);
            string humanUnit = isOpenGun ? playerFaction.HumanUnitInf : playerFaction.HumanUnitTank;
            if (!humanUnit.StartsWith("Data/", StringComparison.OrdinalIgnoreCase))
                humanUnit = "Data/Units/" + humanUnit.TrimStart('/');

            List<CrewSlotDef> slots = info.CrewSlots.Count > 0 ? info.CrewSlots : BuildFallbackSlots(info, playerFaction);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine("[CrewSet_" + csName + "]");
            sb.AppendLine("Type        \tCrewSet");
            sb.AppendLine("Name        \t" + csName);
            sb.AppendLine("Country     \t" + ctryTitle);
            for (int i = 0; i < slots.Count; i++)
            {
                CrewSlotDef cs = slots[i];
                string pre = string.Format("Crew{0:00}_", i + 1);
                string cp = !string.IsNullOrEmpty(cs.PlacementName) ? cs.PlacementName : (!string.IsNullOrEmpty(cs.Job) ? cs.Job : "Commander");
                string job = !string.IsNullOrEmpty(cs.Job) ? cs.Job : "Infantry";
                string rank = i == 0 ? playerFaction.DefaultRankCmd : playerFaction.DefaultRankCrew;
                sb.AppendLine(pre + "CP   \t" + cp);
                sb.AppendLine(pre + "Job  \t" + job);
                sb.AppendLine(pre + "Unit \t" + humanUnit);
                sb.AppendLine(pre + "N_Level\tNovice");
                sb.AppendLine(pre + "R_Level\tRegular");
                sb.AppendLine(pre + "V_Level\tVeteran");
                sb.AppendLine(pre + "E_Level\tElite");
                sb.AppendLine(pre + "Rank \t" + rank);
            }

            if (hasPaint && !string.IsNullOrEmpty(summerSkinTarget))
            {
                string vsSummer = "DC_" + ctryUpper + "_Summer";
                string vsWinter = "DC_" + ctryUpper + "_Winter";

                sb.AppendLine();
                sb.AppendLine("[VehicleSkin_" + vsSummer + "]");
                sb.AppendLine("Type        \tVehicleSkin");
                sb.AppendLine("Name        \t" + vsSummer);
                sb.AppendLine("Skin        \t" + summerSkinTarget);
                sb.AppendLine("Division    \t" + divName);
                sb.AppendLine("Camouflage  \t1");
                sb.AppendLine("Date1       \t01.01.1936 31.12.1960");

                sb.AppendLine();
                sb.AppendLine("[VehicleSkin_" + vsWinter + "]");
                sb.AppendLine("Type        \tVehicleSkin");
                sb.AppendLine("Name        \t" + vsWinter);
                sb.AppendLine("Skin        \t" + (!string.IsNullOrEmpty(winterSkinTarget) ? winterSkinTarget : summerSkinTarget));
                sb.AppendLine("Division    \t" + divName);
                sb.AppendLine("Camouflage  \t1");
                sb.AppendLine("Date1       \t01.01.1936 31.12.1960");

                res.VehicleSkinName = isWinterMap ? vsWinter : vsSummer;
            }

            // Always start from original vanilla/overlay parts.ini (not previously mutated mod copy),
            // preserving original CP1251 bytes and stripping any stale DC_* sections defensively.
            string dstDir = Path.Combine(modRoot, Path.Combine("Data", Path.Combine("Units", info.RelativeFolder.Replace('/', Path.DirectorySeparatorChar))));
            string dstParts = Path.Combine(dstDir, "parts.ini");
            Directory.CreateDirectory(dstDir);

            byte[] baseBytes = StripDcSectionsBytes(File.ReadAllBytes(info.PartsIniPath), "CrewSet_DC_", "VehicleSkin_DC_");
            byte[] addBytes = Cp1251.GetBytes("\r\n" + sb.ToString());
            byte[] merged = new byte[baseBytes.Length + addBytes.Length];
            Buffer.BlockCopy(baseBytes, 0, merged, 0, baseBytes.Length);
            Buffer.BlockCopy(addBytes, 0, merged, baseBytes.Length, addBytes.Length);
            TextFile.WriteBytesAtomic(dstParts, merged);

            res.CrewSetName = csName;
            return res;
        }

        private static bool EnsureSkinsIniOverride(
            string modRoot,
            string gameRoot,
            string overlayModName,
            UnitCatalogEntry info,
            string playerCountryCode,
            string divName,
            out string summerSkinTarget,
            out string winterSkinTarget)
        {
            summerSkinTarget = null;
            winterSkinTarget = null;
            if (string.IsNullOrEmpty(info.UnitIniPath) || !File.Exists(info.UnitIniPath)) return false;

            string meshName = ReadIniValue(info.UnitIniPath, "MeshName");
            if (string.IsNullOrEmpty(meshName)) return false;

            string meshRel = meshName.Replace('/', Path.DirectorySeparatorChar).Trim();
            string meshDirRel = Path.GetDirectoryName(meshRel);
            if (string.IsNullOrEmpty(meshDirRel)) return false;

            string srcSkinsPath = ModAssetResolver.ResolveReadPath(gameRoot, overlayModName, Path.Combine(meshDirRel, "skins.ini"));
            if (string.IsNullOrEmpty(srcSkinsPath) || !File.Exists(srcSkinsPath)) return false;

            string skinsText = File.ReadAllText(srcSkinsPath, Cp1251);
            List<IniSectionBlock> sections = ParseIniSections(skinsText);

            bool isRus = string.Equals(playerCountryCode, "rus", StringComparison.OrdinalIgnoreCase);
            string ctryUpper = playerCountryCode.ToUpperInvariant();

            // 1. Check if a native captured skin already exists (e.g., Summer2_ger on T-34, summer_ger on ZiS-3)
            IniSectionBlock nativeCaptured = null;
            IniSectionBlock srcSummer = null;
            IniSectionBlock srcWinter = null;
            foreach (IniSectionBlock sec in sections)
            {
                if (!sec.Header.StartsWith("Skin_", StringComparison.OrdinalIgnoreCase)) continue;
                string sName = sec.GetValue("Name");
                if (string.IsNullOrEmpty(sName)) sName = sec.Header.Substring(5);
                string sl = sName.ToLowerInvariant();

                if (!isRus && sl.Contains("_ger")) nativeCaptured = sec;
                if (isRus && sl.Contains("_rus")) nativeCaptured = sec;

                if (sl == "summer1") srcSummer = sec;
                else if (srcSummer == null && sl.StartsWith("summer") && !sl.EndsWith("a") && !sl.Contains("afrika"))
                    srcSummer = sec;

                if (sl == "winter1") srcWinter = sec;
                else if (srcWinter == null && sl.StartsWith("winter"))
                    srcWinter = sec;
            }
            if (srcSummer == null)
            {
                foreach (IniSectionBlock sec in sections)
                    if (sec.Header.StartsWith("Skin_", StringComparison.OrdinalIgnoreCase)) { srcSummer = sec; break; }
            }
            if (srcSummer == null) return false;

            if (srcWinter != null)
            {
                string wn = srcWinter.GetValue("Name");
                winterSkinTarget = !string.IsNullOrEmpty(wn) ? wn : srcWinter.Header.Substring(5);
            }

            // 2. Build [Skin_DC_<FAC>_Summer] (or reuse native captured skin if present)
            StringBuilder appendSb = new StringBuilder();
            if (nativeCaptured != null)
            {
                string nn = nativeCaptured.GetValue("Name");
                summerSkinTarget = !string.IsNullOrEmpty(nn) ? nn : nativeCaptured.Header.Substring(5);
            }
            else
            {
                string customSkinName = "DC_" + ctryUpper + "_Summer";
                string colorScale = isRus ? "0.82 0.90 0.68 1.0" : "0.95 0.85 0.60 1.0";
                string skinBlock = BuildTintedSkinSection(
                    srcSummer, customSkinName, modRoot, gameRoot, overlayModName, colorScale);
                if (!string.IsNullOrEmpty(skinBlock))
                {
                    appendSb.AppendLine();
                    appendSb.Append(skinBlock);
                    summerSkinTarget = customSkinName;
                }
                else
                {
                    string sn = srcSummer.GetValue("Name");
                    summerSkinTarget = !string.IsNullOrEmpty(sn) ? sn : srcSummer.Header.Substring(5);
                }
            }

            // 3. Build [Division_DC_<FAC>] replacing enemy crosses/digits/WH plates with player markings
            IniSectionBlock bestDiv = PickBestDivisionTemplate(sections);
            appendSb.AppendLine();
            appendSb.Append(BuildCapturedDivisionSection(bestDiv, divName, isRus));

            string dstSkinsDir = Path.Combine(modRoot, meshDirRel);
            Directory.CreateDirectory(dstSkinsDir);
            string dstSkinsPath = Path.Combine(dstSkinsDir, "skins.ini");

            // Preserve any previously written DC_<OTHER_FAC> sections if both factions share a mesh,
            // while replacing our own DC_<FAC> sections cleanly.
            byte[] srcRaw = File.Exists(dstSkinsPath) ? File.ReadAllBytes(dstSkinsPath) : File.ReadAllBytes(srcSkinsPath);
            byte[] cleanRaw = StripDcSectionsBytes(srcRaw, "Skin_DC_" + ctryUpper + "_", "Division_DC_" + ctryUpper);
            byte[] addRaw = Cp1251.GetBytes("\r\n" + appendSb.ToString());
            byte[] merged = new byte[cleanRaw.Length + addRaw.Length];
            Buffer.BlockCopy(cleanRaw, 0, merged, 0, cleanRaw.Length);
            Buffer.BlockCopy(addRaw, 0, merged, cleanRaw.Length, addRaw.Length);
            TextFile.WriteBytesAtomic(dstSkinsPath, merged);

            return true;
        }

        private static string BuildTintedSkinSection(
            IniSectionBlock srcSkin,
            string customSkinName,
            string modRoot,
            string gameRoot,
            string overlayModName,
            string colorScale)
        {
            string origSkinPath = srcSkin.GetValue("SkinPath");
            string origDmgIcon = srcSkin.GetValue("DamageIcon");

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("[Skin_" + customSkinName + "]");
            sb.AppendLine("Type    Skin");
            sb.AppendLine("Name    " + customSkinName);
            if (!string.IsNullOrEmpty(origSkinPath))
                sb.AppendLine("SkinPath        " + origSkinPath);
            if (!string.IsNullOrEmpty(origDmgIcon))
                sb.AppendLine("DamageIcon      " + origDmgIcon);

            int writtenMats = 0;
            foreach (string rawLine in srcSkin.Lines)
            {
                string trimmed = rawLine.Trim();
                if (!trimmed.StartsWith("Material", StringComparison.OrdinalIgnoreCase)) continue;
                string[] toks = Regex.Split(trimmed, @"\s+");
                if (toks.Length < 3) continue;

                string matKey = toks[0];
                string slotName = toks[1];
                string relMat = toks[2];

                string finalRelMat = relMat;
                if (ShouldTintMaterialSlot(slotName))
                {
                    string tinted = CreateTintedMatWrapper(modRoot, gameRoot, overlayModName, relMat, customSkinName, colorScale);
                    if (!string.IsNullOrEmpty(tinted))
                    {
                        finalRelMat = tinted;
                        writtenMats++;
                    }
                }
                sb.AppendLine(string.Format("{0,-15} {1,-14} {2}", matKey, slotName, finalRelMat));
            }
            return writtenMats > 0 ? sb.ToString() : null;
        }

        private static bool ShouldTintMaterialSlot(string slotName)
        {
            if (string.IsNullOrEmpty(slotName)) return false;
            string s = slotName.ToLowerInvariant();
            if (s.StartsWith("mattr")) return false;   // tracks stay metallic dark
            if (s == "inter" || s.StartsWith("inter_")) return false;
            if (s == "box" || s.Contains("glass")) return false;
            return true;
        }

        private static string CreateTintedMatWrapper(
            string modRoot,
            string gameRoot,
            string overlayModName,
            string relMatPath,
            string skinFolderName,
            string colorScale)
        {
            string normRel = relMatPath.Replace('/', Path.DirectorySeparatorChar).Trim();
            string srcFull = ModAssetResolver.ResolveReadPath(gameRoot, overlayModName, normRel);
            if (string.IsNullOrEmpty(srcFull) || !File.Exists(srcFull)) return null;

            string matDirRel = Path.GetDirectoryName(normRel);
            string matFile = Path.GetFileName(normRel);
            if (string.IsNullOrEmpty(matDirRel) || string.IsNullOrEmpty(matFile)) return null;

            string origSubdir = Path.GetFileName(matDirRel);
            string parentDirRel = Path.GetDirectoryName(matDirRel);
            if (string.IsNullOrEmpty(parentDirRel) || string.IsNullOrEmpty(origSubdir)) return null;

            string dstRelDir = Path.Combine(parentDirRel, skinFolderName);
            string dstRelFile = Path.Combine(dstRelDir, matFile);
            string dstFull = Path.Combine(modRoot, dstRelFile);

            string[] lines = File.ReadAllLines(srcFull, Cp1251);
            StringBuilder sb = new StringBuilder();
            bool inLayer0 = false;
            bool colorWrittenInLayer0 = false;

            foreach (string line in lines)
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("["))
                {
                    if (inLayer0 && !colorWrittenInLayer0)
                    {
                        sb.AppendLine("  ColorScale " + colorScale);
                        colorWrittenInLayer0 = true;
                    }
                    inLayer0 = string.Equals(trimmed, "[Layer0]", StringComparison.OrdinalIgnoreCase);
                    sb.AppendLine(line);
                    continue;
                }

                // Rewrite bare relative TextureName (e.g. skin1.dds -> ../summer1/skin1.dds)
                Match tm = Regex.Match(line, @"^(\s*TextureName\s+)(\S+)(.*)$", RegexOptions.IgnoreCase);
                if (tm.Success)
                {
                    string tex = tm.Groups[2].Value;
                    if (!tex.Contains("/") && !tex.Contains("\\"))
                    {
                        sb.AppendLine(tm.Groups[1].Value + "../" + origSubdir + "/" + tex + tm.Groups[3].Value);
                        continue;
                    }
                }

                if (inLayer0 && Regex.IsMatch(trimmed, @"^ColorScale\b", RegexOptions.IgnoreCase))
                {
                    sb.AppendLine("  ColorScale " + colorScale);
                    colorWrittenInLayer0 = true;
                    continue;
                }

                sb.AppendLine(line);
            }
            if (inLayer0 && !colorWrittenInLayer0)
                sb.AppendLine("  ColorScale " + colorScale);

            Directory.CreateDirectory(Path.GetDirectoryName(dstFull));
            TextFile.WriteBytesAtomic(dstFull, Cp1251.GetBytes(sb.ToString()));
            return dstRelFile;
        }

        private static IniSectionBlock PickBestDivisionTemplate(List<IniSectionBlock> sections)
        {
            IniSectionBlock withCrossAndDigits = null;
            IniSectionBlock withCross = null;
            IniSectionBlock withDigits = null;
            IniSectionBlock fallback = null;

            foreach (IniSectionBlock sec in sections)
            {
                if (!sec.Header.StartsWith("Division_", StringComparison.OrdinalIgnoreCase)) continue;
                if (sec.Header.StartsWith("Division_DC_", StringComparison.OrdinalIgnoreCase)) continue;
                bool hasCross = !string.IsNullOrEmpty(sec.GetValue("SignBones_Cross"));
                bool hasDigits = !string.IsNullOrEmpty(sec.GetValue("Digits_Big"));
                if (hasCross && hasDigits && withCrossAndDigits == null) withCrossAndDigits = sec;
                else if (hasCross && withCross == null) withCross = sec;
                else if (hasDigits && withDigits == null) withDigits = sec;
                else if (fallback == null) fallback = sec;
            }
            return withCrossAndDigits ?? withCross ?? withDigits ?? fallback;
        }

        private static string BuildCapturedDivisionSection(IniSectionBlock tpl, string divName, bool isRus)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("[Division_" + divName + "]");
            sb.AppendLine("Type    Division");
            sb.AppendLine("Name    " + divName);
            sb.AppendLine("DivisionComment _empty_");

            if (tpl != null)
            {
                // Keep tactical big numbers if the mesh has big digit bones, using player faction digits
                string digitsBig = tpl.GetValue("Digits_Big");
                if (!string.IsNullOrEmpty(digitsBig))
                {
                    sb.AppendLine("Digits_Big      " + digitsBig);
                    foreach (string rawLine in tpl.Lines)
                    {
                        string t = rawLine.Trim();
                        if (t.StartsWith("DigitsBones_Big_", StringComparison.OrdinalIgnoreCase))
                            sb.AppendLine(t);
                    }
                    sb.AppendLine("DigitsMaterialsPath_Big " + (isRus ? "3dobj/digits/rus/Kursk_White" : "3dobj/digits/ger/Kursk_White_contur"));
                }

                // Swap national emblem (Cross <-> Red Star) on the mesh's marker bones;
                // intentionally omit WH license plates (SignBones_WH / Digits_Small) and enemy regiment emblems!
                string crossBones = tpl.GetValue("SignBones_Cross");
                if (!string.IsNullOrEmpty(crossBones))
                {
                    sb.AppendLine("SignMaterial_Cross      " + (isRus ? "3dobj/Markers/marker_rus.mat" : "3dobj/Markers/marker_ger.mat"));
                    sb.AppendLine("SignBones_Cross         " + crossBones);
                }
            }
            return sb.ToString();
        }

        private static string ReadIniValue(string path, string key)
        {
            foreach (string raw in File.ReadAllLines(path, Cp1251))
            {
                string line = raw;
                int cmt = line.IndexOf("//", StringComparison.Ordinal);
                if (cmt >= 0) line = line.Substring(0, cmt);
                string t = line.Trim();
                if (t.Length == 0 || t.StartsWith("[")) continue;
                Match m = Regex.Match(t, @"^(\S+)\s+(.+)$");
                if (m.Success && string.Equals(m.Groups[1].Value, key, StringComparison.OrdinalIgnoreCase))
                    return m.Groups[2].Value.Trim();
            }
            return null;
        }

        private static List<IniSectionBlock> ParseIniSections(string text)
        {
            List<IniSectionBlock> list = new List<IniSectionBlock>();
            IniSectionBlock cur = null;
            using (StringReader sr = new StringReader(text))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    string t = line.Trim();
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        cur = new IniSectionBlock(t.Substring(1, t.Length - 2).Trim());
                        list.Add(cur);
                    }
                    else if (cur != null)
                    {
                        cur.Lines.Add(line);
                    }
                }
            }
            return list;
        }

        private static byte[] StripDcSectionsBytes(byte[] raw, string prefix1, string prefix2)
        {
            string text = Cp1251.GetString(raw);
            if (text.IndexOf("[" + prefix1, StringComparison.OrdinalIgnoreCase) < 0 &&
                (string.IsNullOrEmpty(prefix2) || text.IndexOf("[" + prefix2, StringComparison.OrdinalIgnoreCase) < 0))
                return raw;

            StringBuilder sb = new StringBuilder(text.Length);
            bool skipping = false;
            using (StringReader sr = new StringReader(text))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    string t = line.Trim();
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        string hdr = t.Substring(1, t.Length - 2).Trim();
                        skipping = hdr.StartsWith(prefix1, StringComparison.OrdinalIgnoreCase) ||
                                   (!string.IsNullOrEmpty(prefix2) && hdr.StartsWith(prefix2, StringComparison.OrdinalIgnoreCase));
                    }
                    if (!skipping) sb.AppendLine(line);
                }
            }
            return Cp1251.GetBytes(sb.ToString());
        }

        private static string TitleCountry(string code)
        {
            if (string.IsNullOrEmpty(code)) return "Rus";
            string l = code.Trim().ToLowerInvariant();
            if (l.Length == 1) return l.ToUpperInvariant();
            return char.ToUpperInvariant(l[0]) + l.Substring(1);
        }

        private static List<CrewSlotDef> BuildFallbackSlots(UnitCatalogEntry info, FactionConfig side)
        {
            List<CrewSlotDef> list = new List<CrewSlotDef>();
            string[] jobs = new[] { "commander", "driver", "shooter", "loader" };
            for (int i = 0; i < jobs.Length; i++)
            {
                list.Add(new CrewSlotDef
                {
                    SlotIndex = (i + 1).ToString("00"),
                    Job = jobs[i],
                    HumanUnitPath = side.HumanUnitTank,
                    Rank = i == 0 ? side.DefaultRankCmd : side.DefaultRankCrew
                });
            }
            return list;
        }

        private sealed class IniSectionBlock
        {
            public readonly string Header;
            public readonly List<string> Lines = new List<string>();
            public IniSectionBlock(string header) { Header = header; }
            public string GetValue(string key)
            {
                foreach (string raw in Lines)
                {
                    string line = raw;
                    int cmt = line.IndexOf("//", StringComparison.Ordinal);
                    if (cmt >= 0) line = line.Substring(0, cmt);
                    string t = line.Trim();
                    if (t.Length == 0) continue;
                    Match m = Regex.Match(t, @"^(\S+)\s+(.+)$");
                    if (m.Success && string.Equals(m.Groups[1].Value, key, StringComparison.OrdinalIgnoreCase))
                        return m.Groups[2].Value.Trim();
                }
                return null;
            }
        }
    }
}
