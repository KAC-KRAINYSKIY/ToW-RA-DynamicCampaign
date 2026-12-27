using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ToWDynamicCampaign
{
    public enum CoverKind
    {
        Fortification = 0,
        Building = 1
    }

    public sealed class MapCoverPoint
    {
        public string Name;
        public CoverKind Kind;
        public float X;
        public float Y;
        public float Azimut;
    }

    /// <summary>
    /// Reads static fortifications (trenches, DZOT bunkers, sandbags, brustvers) and buildings
    /// (huts, barns) from &lt;GameRoot&gt;\Maps\&lt;mapName&gt;\actors.static so defending AI overflow
    /// infantry can take real cover around the defense point.
    /// </summary>
    public static class MapCoverCatalog
    {
        private const int ExpectedMagic = unchecked((int)0xFFFF0003);

        public static List<MapCoverPoint> Load(string gameRoot, string mapName)
        {
            return Load(gameRoot, mapName, string.Empty);
        }

        public static List<MapCoverPoint> Load(string gameRoot, string mapName, string overlayModName)
        {
            List<MapCoverPoint> result = new List<MapCoverPoint>();
            if (string.IsNullOrEmpty(gameRoot) || string.IsNullOrEmpty(mapName))
                return result;

            string path = ModAssetResolver.ResolveReadPath(gameRoot, overlayModName, "Maps/" + mapName + "/actors.static");
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return result;

            try
            {
                byte[] data = File.ReadAllBytes(path);
                if (data.Length < 12) return result;

                int pos = 0;
                int magic = ReadBEInt32(data, ref pos);
                if (magic != ExpectedMagic) return result;

                int classCount = ReadBEInt32(data, ref pos);
                if (classCount <= 0 || classCount > 10000) return result;

                string[] shortNames = new string[classCount];
                CoverKind?[] kinds = new CoverKind?[classCount];
                for (int i = 0; i < classCount; i++)
                {
                    if (pos + 2 > data.Length) return result;
                    int len = ReadBEUInt16(data, ref pos);
                    if (pos + len > data.Length) return result;
                    string full = Encoding.UTF8.GetString(data, pos, len);
                    pos += len;

                    int dollar = full.LastIndexOf('$');
                    string shortName = dollar >= 0 && dollar + 1 < full.Length ? full.Substring(dollar + 1) : full;
                    shortNames[i] = shortName;
                    kinds[i] = ClassifyActor(shortName);
                }

                if (pos + 4 > data.Length) return result;
                int actorCount = ReadBEInt32(data, ref pos);
                if (actorCount <= 0 || actorCount > 200000) return result;

                for (int i = 0; i < actorCount; i++)
                {
                    if (pos + 19 > data.Length) break;
                    int classIdx = ReadBEInt32(data, ref pos);
                    pos += 2; // flags / group id
                    float x = ReadBESingle(data, ref pos);
                    float y = ReadBESingle(data, ref pos);
                    float az = ReadBESingle(data, ref pos);
                    byte isFlat = data[pos++];
                    if (isFlat == 0)
                    {
                        if (pos + 12 > data.Length) break;
                        pos += 12; // z, pitch, roll
                    }

                    if (classIdx < 0 || classIdx >= classCount) break;
                    CoverKind? kind = kinds[classIdx];
                    if (!kind.HasValue) continue;
                    if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y)) continue;

                    result.Add(new MapCoverPoint
                    {
                        Name = shortNames[classIdx],
                        Kind = kind.Value,
                        X = x,
                        Y = y,
                        Azimut = az
                    });
                }
            }
            catch
            {
                // Graceful fallback if a map uses an unknown actors.static variant.
                return new List<MapCoverPoint>();
            }

            return result;
        }

        public static List<float[]> BuildCoverCandidates(
            List<MapCoverPoint> coverPoints,
            RectBounds defenseArea,
            RectBounds playerArea,
            RectBounds activeTerritory,
            float rearX,
            float rearY,
            float maxOutsideDist,
            float minPlayerGap,
            int seed)
        {
            List<float[]> result = new List<float[]>();
            if (coverPoints == null || coverPoints.Count == 0 || defenseArea == null)
                return result;

            List<RankedCandidate> ranked = new List<RankedCandidate>();
            Random rng = new Random(seed);

            for (int i = 0; i < coverPoints.Count; i++)
            {
                MapCoverPoint cp = coverPoints[i];
                float distDef = SpawnLayoutSolver.DistanceToRect(cp.X, cp.Y, defenseArea);
                if (distDef > maxOutsideDist) continue;

                // Shift behind cover relative to the attacker's direction so soldiers stand
                // on the defending side of trenches/sandbags and safely outside building walls.
                float offset = cp.Kind == CoverKind.Fortification ? 4.5f : 10.5f;
                float px = cp.X + rearX * offset;
                float py = cp.Y + rearY * offset;

                if (activeTerritory != null)
                {
                    if (px < activeTerritory.X + 16f || px > activeTerritory.X + activeTerritory.W - 16f ||
                        py < activeTerritory.Y + 16f || py > activeTerritory.Y + activeTerritory.H - 16f)
                        continue;
                }
                if (playerArea != null && SpawnLayoutSolver.DistanceToRect(px, py, playerArea) < minPlayerGap)
                    continue;

                // Prefer fortifications inside/along RectDefend first, then perimeter fortifications,
                // then buildings inside/around RectDefend.
                float tierScore = cp.Kind == CoverKind.Fortification ? 0f : 200f;
                float score = tierScore + distDef + (float)(rng.NextDouble() * 8.0);
                ranked.Add(new RankedCandidate { X = px, Y = py, Score = score });
            }

            ranked.Sort(delegate(RankedCandidate a, RankedCandidate b) { return a.Score.CompareTo(b.Score); });
            for (int i = 0; i < ranked.Count; i++)
                result.Add(new float[] { ranked[i].X, ranked[i].Y });

            return result;
        }

        private static CoverKind? ClassifyActor(string shortName)
        {
            if (string.IsNullOrEmpty(shortName)) return null;
            if (shortName.IndexOf("Trench", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shortName.IndexOf("Dzot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shortName.IndexOf("SandBag", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shortName.IndexOf("Brustver", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return CoverKind.Fortification;
            }
            if ((shortName.IndexOf("Hut_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 shortName.IndexOf("Barn_", StringComparison.OrdinalIgnoreCase) >= 0) &&
                shortName.IndexOf("Naves", StringComparison.OrdinalIgnoreCase) < 0 &&
                shortName.IndexOf("Zagon", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return CoverKind.Building;
            }
            return null;
        }

        private struct RankedCandidate
        {
            public float X;
            public float Y;
            public float Score;
        }

        private static int ReadBEInt32(byte[] data, ref int pos)
        {
            int val = (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];
            pos += 4;
            return val;
        }

        private static int ReadBEUInt16(byte[] data, ref int pos)
        {
            int val = (data[pos] << 8) | data[pos + 1];
            pos += 2;
            return val;
        }

        private static float ReadBESingle(byte[] data, ref int pos)
        {
            byte[] tmp = new byte[4];
            tmp[0] = data[pos + 3];
            tmp[1] = data[pos + 2];
            tmp[2] = data[pos + 1];
            tmp[3] = data[pos];
            pos += 4;
            return BitConverter.ToSingle(tmp, 0);
        }
    }
}
