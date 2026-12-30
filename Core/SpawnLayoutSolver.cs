using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;

namespace ToWDynamicCampaign
{
    public sealed class PlaceholderSlot
    {
        public string Classification;
        public float X;
        public float Y;
        public float Azimut;
        public bool Used;
        public List<float[]> HumanOffsets = new List<float[]>();
    }

    public sealed class RectBounds
    {
        public float X, Y, W, H;
    }

    public sealed class EnemyDeploymentPlan
    {
        public PlaceholderSlot[] Slots;
        public List<int> CounterAttackInfantryIndices = new List<int>();
        public List<int> CounterAttackArmorIndices = new List<int>();
        public int CoverAssignedInfantryCount;
    }

    /// <summary>
    /// Extracts map rects &amp; template placeholders and computes collision-free, direction-aware,
    /// depth-tiered deployment positions for player and AI forces.
    /// </summary>
    public static class SpawnLayoutSolver
    {
        public static RectBounds ParseTerritoryBounds(string territoryText)
        {
            if (string.IsNullOrEmpty(territoryText)) return null;
            string[] parts = territoryText.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) return null;
            float x, y, w, h;
            if (float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y) &&
                float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out w) &&
                float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out h) &&
                w > 0f && h > 0f)
            {
                return new RectBounds { X = x, Y = y, W = w, H = h };
            }
            return null;
        }

        public static RectBounds ExtractRect(XmlDocument doc, string rectName)
        {
            XmlNodeList rects = doc.SelectNodes("/mission/rects/rect");
            if (rects == null) return null;
            foreach (XmlNode n in rects)
            {
                XmlElement el = n as XmlElement;
                if (el == null) continue;
                if (string.Equals(el.GetAttribute("name"), rectName, StringComparison.OrdinalIgnoreCase))
                {
                    RectBounds rb = new RectBounds();
                    float.TryParse(el.GetAttribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out rb.X);
                    float.TryParse(el.GetAttribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out rb.Y);
                    float.TryParse(el.GetAttribute("width"), NumberStyles.Float, CultureInfo.InvariantCulture, out rb.W);
                    float.TryParse(el.GetAttribute("height"), NumberStyles.Float, CultureInfo.InvariantCulture, out rb.H);
                    return rb;
                }
            }
            return null;
        }

        public static List<PlaceholderSlot> ExtractPlaceholders(XmlDocument doc)
        {
            List<PlaceholderSlot> list = new List<PlaceholderSlot>();
            XmlNodeList nodes = doc.SelectNodes("/mission/ArmyComposition/Placeholders/Placeholder");
            if (nodes == null) return list;
            foreach (XmlNode n in nodes)
            {
                XmlElement el = n as XmlElement;
                if (el == null) continue;
                PlaceholderSlot slot = new PlaceholderSlot();
                slot.Classification = ChildInner(el, "Classification").ToUpperInvariant();
                float[] pt = ParsePoint(ChildInner(el, "Point"));
                slot.X = pt[0];
                slot.Y = pt[1];
                float az;
                float.TryParse(ChildInner(el, "Azimut"), NumberStyles.Float, CultureInfo.InvariantCulture, out az);
                slot.Azimut = az;

                foreach (XmlNode sub in el.ChildNodes)
                {
                    XmlElement sel = sub as XmlElement;
                    if (sel != null && string.Equals(sel.Name, "Placeholder", StringComparison.OrdinalIgnoreCase))
                    {
                        slot.HumanOffsets.Add(ParsePoint(ChildInner(sel, "Point")));
                    }
                }
                list.Add(slot);
            }
            return list;
        }

        public static void FilterEnemyPlaceholders(List<PlaceholderSlot> enemySlots, RectBounds activeTerritory, RectBounds playerArea, float minEnemyGap)
        {
            if (enemySlots == null) return;
            if (activeTerritory != null)
            {
                enemySlots.RemoveAll(delegate(PlaceholderSlot s)
                {
                    return s.X < activeTerritory.X + 12f || s.X > activeTerritory.X + activeTerritory.W - 12f ||
                           s.Y < activeTerritory.Y + 12f || s.Y > activeTerritory.Y + activeTerritory.H - 12f;
                });
            }
            if (playerArea != null && minEnemyGap > 0f)
            {
                enemySlots.RemoveAll(delegate(PlaceholderSlot s)
                {
                    return DistanceToRect(s.X, s.Y, playerArea) < minEnemyGap;
                });
            }
        }

        public static PlaceholderSlot[] AssignEnemySlots(
            List<AiUnitSpec> units,
            List<PlaceholderSlot> templateSlots,
            RectBounds playerArea,
            RectBounds enemyArea,
            bool aiDefending,
            int seed)
        {
            return AssignEnemySlotsWithTactics(
                units, templateSlots, playerArea, enemyArea, null, null, aiDefending, seed).Slots;
        }

        public static EnemyDeploymentPlan AssignEnemySlotsWithTactics(
            List<AiUnitSpec> units,
            List<PlaceholderSlot> templateSlots,
            RectBounds playerArea,
            RectBounds enemyArea,
            RectBounds activeTerritory,
            List<MapCoverPoint> coverPoints,
            bool aiDefending,
            int seed)
        {
            EnemyDeploymentPlan plan = new EnemyDeploymentPlan();
            PlaceholderSlot[] result = new PlaceholderSlot[units.Count];
            plan.Slots = result;
            List<float[]> usedPts = new List<float[]>();

            // Pass 1: exact classification match
            for (int i = 0; i < units.Count; i++)
            {
                string want = (units[i].Classification ?? "TANKS").ToUpperInvariant();
                foreach (PlaceholderSlot s in templateSlots)
                {
                    if (!s.Used && string.Equals(s.Classification, want, StringComparison.OrdinalIgnoreCase))
                    {
                        s.Used = true;
                        result[i] = s;
                        usedPts.Add(new float[] { s.X, s.Y });
                        break;
                    }
                }
            }

            // Pass 2: same-family match (prevents tanks stealing mortar/HMG/artillery gun pits)
            for (int i = 0; i < units.Count; i++)
            {
                if (result[i] != null) continue;
                string wantFam = GetSlotFamily(units[i].Classification, units[i].FullName);
                foreach (PlaceholderSlot s in templateSlots)
                {
                    if (!s.Used && string.Equals(GetSlotFamily(s.Classification), wantFam, StringComparison.OrdinalIgnoreCase))
                    {
                        s.Used = true;
                        result[i] = s;
                        usedPts.Add(new float[] { s.X, s.Y });
                        break;
                    }
                }
            }

            // Compute direction vector from enemyArea center toward playerArea center
            float ecx = enemyArea != null ? enemyArea.X + enemyArea.W * 0.5f : 1200f;
            float ecy = enemyArea != null ? enemyArea.Y + enemyArea.H * 0.5f : 1200f;
            float pcx = playerArea != null ? playerArea.X + playerArea.W * 0.5f : ecx;
            float pcy = playerArea != null ? playerArea.Y + playerArea.H * 0.5f : ecy - 500f;
            float fdx = pcx - ecx;
            float fdy = pcy - ecy;
            float flen = (float)Math.Sqrt(fdx * fdx + fdy * fdy);
            if (flen < 1f) { fdx = 0f; fdy = -1f; flen = 1f; }
            float toPlayerX = fdx / flen;
            float toPlayerY = fdy / flen;
            float rearX = -toPlayerX;
            float rearY = -toPlayerY;
            float perpX = -toPlayerY;
            float perpY = toPlayerX;
            float faceAz = (float)(((Math.Atan2(toPlayerY, toPlayerX) * 180.0 / Math.PI) + 360.0) % 360.0);

            float halfW = enemyArea != null ? enemyArea.W * 0.5f : 140f;
            float halfH = enemyArea != null ? enemyArea.H * 0.5f : 120f;
            float maxDepth = Math.Max(40f, Math.Abs(rearX) * halfW + Math.Abs(rearY) * halfH);
            float maxSide = Math.Max(40f, Math.Abs(perpX) * halfW + Math.Abs(perpY) * halfH);

            Random rng = new Random(seed);
            int armorIdx = 0;
            int gunRearIdx = 0;
            int frontIdx = 0;

            // Collect defending AI overflow infantry BEFORE Pass 3 so they do not steal gun pits
            // and can be assigned to real cover around RectDefend or a coordinated armor counterattack.
            List<int> overflowInfantry = new List<int>();
            if (aiDefending)
            {
                for (int i = 0; i < units.Count; i++)
                {
                    if (result[i] == null && GetSlotFamily(units[i].Classification, units[i].FullName) == "INFANTRY")
                        overflowInfantry.Add(i);
                }
            }

            // Pass 3: direction-aware, depth-tiered, staggered dispersed placement for remaining non-overflow units
            for (int i = 0; i < units.Count; i++)
            {
                if (result[i] != null) continue;
                string want = (units[i].Classification ?? "TANKS").ToUpperInvariant();
                string fam = GetSlotFamily(want, units[i].FullName);
                if (aiDefending && fam == "INFANTRY") continue;

                if (fam != "ARMOR")
                {
                    foreach (PlaceholderSlot s in templateSlots)
                    {
                        if (!s.Used && GetSlotFamily(s.Classification) != "ARMOR")
                        {
                            s.Used = true;
                            result[i] = s;
                            usedPts.Add(new float[] { s.X, s.Y });
                            break;
                        }
                    }
                    if (result[i] != null) continue;
                }

                float depthMin, depthMax, spacing;
                int slotIdx;
                if (aiDefending && fam == "ARMOR")
                {
                    depthMin = 0.32f; depthMax = 0.88f; spacing = 26f;
                    slotIdx = armorIdx++;
                }
                else if (aiDefending && IsRearGun(want))
                {
                    depthMin = 0.10f; depthMax = 0.78f; spacing = 22f;
                    slotIdx = gunRearIdx++;
                }
                else if (aiDefending)
                {
                    depthMin = -0.35f; depthMax = 0.20f; spacing = 20f;
                    slotIdx = frontIdx++;
                }
                else
                {
                    depthMin = -0.55f; depthMax = 0.65f; spacing = 24f;
                    slotIdx = armorIdx++;
                }

                float placedX, placedY;
                PlaceFallbackPoint(
                    enemyArea, playerArea, ecx, ecy, rearX, rearY, perpX, perpY, maxDepth, maxSide,
                    depthMin, depthMax, spacing, slotIdx, aiDefending && fam == "ARMOR", usedPts, rng,
                    out placedX, out placedY);

                usedPts.Add(new float[] { placedX, placedY });
                float azJitter = (float)((rng.NextDouble() - 0.5) * 20.0);
                result[i] = new PlaceholderSlot
                {
                    Classification = want,
                    X = placedX,
                    Y = placedY,
                    Azimut = (faceAz + azJitter + 360f) % 360f,
                    Used = true
                };
            }

            // Pass 4 (AI Defense Tactics): Assign overflow infantry either to real cover around RectDefend
            // or to an early combined-arms counterattack task force alongside a portion of mobile armor.
            if (aiDefending && overflowInfantry.Count > 0)
            {
                List<int> mobileArmorIndices = new List<int>();
                for (int i = 0; i < units.Count; i++)
                {
                    if (result[i] != null && GetSlotFamily(units[i].Classification, units[i].FullName) == "ARMOR")
                        mobileArmorIndices.Add(i);
                }

                int caInfCount = 0;
                if (mobileArmorIndices.Count >= 2)
                {
                    // Shuffle mobile armor deterministically and detach ~40% (keeping at least 1 defending).
                    for (int i = mobileArmorIndices.Count - 1; i > 0; i--)
                    {
                        int j = rng.Next(i + 1);
                        int tmp = mobileArmorIndices[i];
                        mobileArmorIndices[i] = mobileArmorIndices[j];
                        mobileArmorIndices[j] = tmp;
                    }
                    int caArmorCount = Math.Max(1, Math.Min(mobileArmorIndices.Count - 1, (int)Math.Round(mobileArmorIndices.Count * 0.40)));
                    for (int i = 0; i < caArmorCount; i++)
                        plan.CounterAttackArmorIndices.Add(mobileArmorIndices[i]);

                    if (overflowInfantry.Count == 1)
                        caInfCount = rng.Next(2) == 0 ? 1 : 0;
                    else
                        caInfCount = Math.Max(1, Math.Min(overflowInfantry.Count - 1, (int)Math.Round(overflowInfantry.Count * 0.50)));
                }

                int coverCount = overflowInfantry.Count - caInfCount;
                List<float[]> coverCandidates = MapCoverCatalog.BuildCoverCandidates(
                    coverPoints, enemyArea, playerArea, activeTerritory, rearX, rearY, 140f, 305f, seed ^ 0x5A3C);

                // 4a. Cover-seeking overflow infantry around the defense point
                for (int k = 0; k < coverCount; k++)
                {
                    int uIdx = overflowInfantry[k];
                    string want = (units[uIdx].Classification ?? "DETACHMENT").ToUpperInvariant();
                    float placedX = ecx, placedY = ecy;
                    bool gotCover = false;

                    for (int pass = 0; pass < 2 && !gotCover; pass++)
                    {
                        float minDist = pass == 0 ? 18f : 12f;
                        float minDistSq = minDist * minDist;
                        for (int c = 0; c < coverCandidates.Count; c++)
                        {
                            float cx = coverCandidates[c][0];
                            float cy = coverCandidates[c][1];
                            bool ok = true;
                            for (int u = 0; u < usedPts.Count; u++)
                            {
                                float dx = cx - usedPts[u][0];
                                float dy = cy - usedPts[u][1];
                                if (dx * dx + dy * dy < minDistSq) { ok = false; break; }
                            }
                            if (ok)
                            {
                                placedX = cx;
                                placedY = cy;
                                gotCover = true;
                                plan.CoverAssignedInfantryCount++;
                                break;
                            }
                        }
                    }

                    if (!gotCover)
                    {
                        PlaceFallbackPoint(
                            enemyArea, playerArea, ecx, ecy, rearX, rearY, perpX, perpY, maxDepth, maxSide,
                            -0.35f, 0.25f, 20f, frontIdx++, false, usedPts, rng,
                            out placedX, out placedY);
                    }

                    usedPts.Add(new float[] { placedX, placedY });
                    float azJitter = (float)((rng.NextDouble() - 0.5) * 18.0);
                    result[uIdx] = new PlaceholderSlot
                    {
                        Classification = want,
                        X = placedX,
                        Y = placedY,
                        Azimut = (faceAz + azJitter + 360f) % 360f,
                        Used = true
                    };
                }

                // 4b. Counterattack overflow infantry paired directly beside escorting armor
                for (int k = 0; k < caInfCount; k++)
                {
                    int uIdx = overflowInfantry[coverCount + k];
                    string want = (units[uIdx].Classification ?? "DETACHMENT").ToUpperInvariant();
                    PlaceholderSlot escort = result[plan.CounterAttackArmorIndices[k % plan.CounterAttackArmorIndices.Count]];
                    float placedX = escort.X;
                    float placedY = escort.Y;
                    bool placed = false;

                    for (int attempt = 0; attempt < 24; attempt++)
                    {
                        double angle = (attempt * 0.95) + rng.NextDouble() * 0.4;
                        float dist = 15f + (attempt / 8) * 7f;
                        float cx = escort.X + (float)(Math.Cos(angle) * dist);
                        float cy = escort.Y + (float)(Math.Sin(angle) * dist);

                        if (activeTerritory != null)
                            ClampPointToRect(ref cx, ref cy, activeTerritory, 18f);
                        if (playerArea != null && attempt < 20 && DistanceToRect(cx, cy, playerArea) < 305f)
                            continue;

                        bool ok = true;
                        float minSq = attempt < 14 ? (13f * 13f) : (9f * 9f);
                        for (int u = 0; u < usedPts.Count; u++)
                        {
                            float dx = cx - usedPts[u][0];
                            float dy = cy - usedPts[u][1];
                            if (dx * dx + dy * dy < minSq) { ok = false; break; }
                        }
                        if (ok)
                        {
                            placedX = cx;
                            placedY = cy;
                            placed = true;
                            break;
                        }
                    }

                    if (!placed)
                    {
                        placedX = escort.X + perpX * 16f;
                        placedY = escort.Y + perpY * 16f;
                        if (activeTerritory != null)
                            ClampPointToRect(ref placedX, ref placedY, activeTerritory, 18f);
                    }

                    usedPts.Add(new float[] { placedX, placedY });
                    plan.CounterAttackInfantryIndices.Add(uIdx);
                    float azJitter = (float)((rng.NextDouble() - 0.5) * 16.0);
                    result[uIdx] = new PlaceholderSlot
                    {
                        Classification = want,
                        X = placedX,
                        Y = placedY,
                        Azimut = (faceAz + azJitter + 360f) % 360f,
                        Used = true
                    };
                }

                // Do not send detached armor alone if no infantry joined the counterattack group.
                if (plan.CounterAttackInfantryIndices.Count == 0)
                    plan.CounterAttackArmorIndices.Clear();
            }

            return plan;
        }

        private static void PlaceFallbackPoint(
            RectBounds enemyArea,
            RectBounds playerArea,
            float ecx,
            float ecy,
            float rearX,
            float rearY,
            float perpX,
            float perpY,
            float maxDepth,
            float maxSide,
            float depthMin,
            float depthMax,
            float spacing,
            int slotIdx,
            bool requireRearArmor,
            List<float[]> usedPts,
            Random rng,
            out float placedX,
            out float placedY)
        {
            placedX = ecx;
            placedY = ecy;
            bool found = false;
            for (int attempt = 0; attempt < 48; attempt++)
            {
                float spanSide = Math.Max(20f, maxSide - 16f);
                int perRow = Math.Max(3, (int)((spanSide * 2f) / spacing));
                float laneFrac;
                float depthFrac;
                if (attempt < 1)
                {
                    int col = slotIdx % perRow;
                    int row = slotIdx / perRow;
                    float rowStagger = (row % 2 == 1) ? 0.5f : 0f;
                    laneFrac = ((col + 0.5f + rowStagger) / perRow) * 2f - 1f;
                    if (laneFrac > 0.92f) laneFrac -= 1.84f;
                    depthFrac = Math.Min(1f, (row * 0.42f) + 0.15f);
                }
                else
                {
                    laneFrac = (float)(rng.NextDouble() * 1.8 - 0.9);
                    depthFrac = (float)rng.NextDouble();
                }

                float jitterS = (float)((rng.NextDouble() - 0.5) * 14.0);
                float jitterD = (float)((rng.NextDouble() - 0.5) * 12.0);
                float sideOff = laneFrac * spanSide + jitterS;
                float depthT = depthMin + depthFrac * (depthMax - depthMin);
                float depthOff = depthT * maxDepth + jitterD;

                float cx = ecx + perpX * sideOff + rearX * depthOff;
                float cy = ecy + perpY * sideOff + rearY * depthOff;
                ClampPointToRect(ref cx, ref cy, enemyArea, 14f);

                if (requireRearArmor && enemyArea != null && maxDepth > 40f)
                {
                    float projRear = (cx - ecx) * rearX + (cy - ecy) * rearY;
                    if (projRear < maxDepth * 0.25f && attempt < 40) continue;
                }

                if (playerArea != null && attempt < 44 && DistanceToRect(cx, cy, playerArea) < 305f)
                    continue;

                bool ok = true;
                float minDistSq = attempt < 24 ? (spacing * spacing) : (16f * 16f);
                foreach (float[] p in usedPts)
                {
                    float ddx = cx - p[0];
                    float ddy = cy - p[1];
                    if (ddx * ddx + ddy * ddy < minDistSq) { ok = false; break; }
                }
                if (ok)
                {
                    placedX = cx;
                    placedY = cy;
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                float fallbackDepth = requireRearArmor ? maxDepth * 0.55f : 0f;
                placedX = ecx + rearX * fallbackDepth + (float)((rng.NextDouble() - 0.5) * 30.0);
                placedY = ecy + rearY * fallbackDepth + (float)((rng.NextDouble() - 0.5) * 30.0);
                ClampPointToRect(ref placedX, ref placedY, enemyArea, 14f);
                if (playerArea != null && DistanceToRect(placedX, placedY, playerArea) < 305f)
                {
                    placedX = ecx + rearX * (maxDepth * 0.85f) + (float)((rng.NextDouble() - 0.5) * 30.0);
                    placedY = ecy + rearY * (maxDepth * 0.85f) + (float)((rng.NextDouble() - 0.5) * 30.0);
                    ClampPointToRect(ref placedX, ref placedY, enemyArea, 14f);
                }
            }
        }

        public static PlaceholderSlot ClaimPlaceholder(List<PlaceholderSlot> slots, string classification, RectBounds fallbackRect, ref int fallbackIdx)
        {
            string want = (classification ?? "TANKS").ToUpperInvariant();
            foreach (PlaceholderSlot s in slots)
            {
                if (!s.Used && string.Equals(s.Classification, want, StringComparison.OrdinalIgnoreCase))
                {
                    s.Used = true;
                    return s;
                }
            }
            foreach (PlaceholderSlot s in slots)
            {
                if (s.Used) continue;
                bool wantDet = want == "DETACHMENT";
                bool slotDet = s.Classification == "DETACHMENT";
                if (wantDet == slotDet)
                {
                    s.Used = true;
                    return s;
                }
            }
            foreach (PlaceholderSlot s in slots)
            {
                if (!s.Used)
                {
                    s.Used = true;
                    return s;
                }
            }
            float bx = fallbackRect != null ? fallbackRect.X + 20f : 900f;
            float by = fallbackRect != null ? fallbackRect.Y + 20f : 900f;
            float bw = fallbackRect != null && fallbackRect.W > 40f ? fallbackRect.W - 40f : 160f;
            int cols = Math.Max(3, (int)(bw / 18f));
            int col = fallbackIdx % cols;
            int row = fallbackIdx / cols;
            fallbackIdx++;
            return new PlaceholderSlot
            {
                Classification = want,
                X = bx + col * 18f,
                Y = by + row * 18f,
                Azimut = 90f,
                Used = true
            };
        }

        public static float RectDistance(RectBounds a, RectBounds b)
        {
            if (a == null || b == null) return float.MaxValue;
            float dx = Math.Max(0f, Math.Max(a.X - (b.X + b.W), b.X - (a.X + a.W)));
            float dy = Math.Max(0f, Math.Max(a.Y - (b.Y + b.H), b.Y - (a.Y + a.H)));
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        public static bool EnsureSeparatedAreas(
            ref RectBounds playerArea,
            ref RectBounds enemyArea,
            RectBounds activeTerritory,
            List<PlaceholderSlot> playerSlots,
            List<PlaceholderSlot> enemySlots,
            float minGap)
        {
            if (playerArea == null || enemyArea == null || RectDistance(playerArea, enemyArea) >= minGap)
                return false;

            RectBounds origPlayer = playerArea;
            float pSize = Math.Max(0f, playerArea.W) * Math.Max(0f, playerArea.H);
            float eSize = Math.Max(0f, enemyArea.W) * Math.Max(0f, enemyArea.H);

            if (pSize >= eSize)
            {
                playerArea = TrimRectAwayFrom(playerArea, enemyArea, activeTerritory, playerSlots, minGap);
                if (RectDistance(playerArea, enemyArea) < minGap)
                    enemyArea = TrimRectAwayFrom(enemyArea, playerArea, activeTerritory, enemySlots, minGap);
            }
            else
            {
                enemyArea = TrimRectAwayFrom(enemyArea, playerArea, activeTerritory, enemySlots, minGap);
                if (RectDistance(playerArea, enemyArea) < minGap)
                    playerArea = TrimRectAwayFrom(playerArea, enemyArea, activeTerritory, playerSlots, minGap);
            }

            bool playerTrimmed = !ReferenceEquals(playerArea, origPlayer) &&
                (Math.Abs(playerArea.X - origPlayer.X) > 0.1f ||
                 Math.Abs(playerArea.Y - origPlayer.Y) > 0.1f ||
                 Math.Abs(playerArea.W - origPlayer.W) > 0.1f ||
                 Math.Abs(playerArea.H - origPlayer.H) > 0.1f);

            if (playerTrimmed && playerSlots != null && playerArea != null)
            {
                RectBounds pa = playerArea;
                bool anyInside = false;
                for (int i = 0; i < playerSlots.Count; i++)
                {
                    if (IsPointInRect(playerSlots[i].X, playerSlots[i].Y, pa)) { anyInside = true; break; }
                }
                if (anyInside)
                {
                    playerSlots.RemoveAll(delegate(PlaceholderSlot s)
                    {
                        return !IsPointInRect(s.X, s.Y, pa);
                    });
                }
            }
            return playerTrimmed;
        }

        private static RectBounds TrimRectAwayFrom(
            RectBounds target,
            RectBounds avoid,
            RectBounds activeTerritory,
            List<PlaceholderSlot> slots,
            float minGap)
        {
            if (target == null || avoid == null || RectDistance(target, avoid) >= minGap)
                return target;

            RectBounds baseRect = IntersectRects(target, activeTerritory);
            if (baseRect == null) baseRect = target;

            RectBounds best = PickBestHalfPlaneCut(baseRect, avoid, slots, minGap);
            if (best == null && activeTerritory != null)
                best = PickBestHalfPlaneCut(activeTerritory, avoid, slots, minGap);

            return best ?? target;
        }

        private static RectBounds PickBestHalfPlaneCut(RectBounds baseRect, RectBounds avoid, List<PlaceholderSlot> slots, float minGap)
        {
            float tx1 = baseRect.X;
            float ty1 = baseRect.Y;
            float tx2 = baseRect.X + baseRect.W;
            float ty2 = baseRect.Y + baseRect.H;
            float ax1 = avoid.X;
            float ay1 = avoid.Y;
            float ax2 = avoid.X + avoid.W;
            float ay2 = avoid.Y + avoid.H;

            RectBounds[] cands = new[]
            {
                new RectBounds { X = tx1, Y = ty1, W = (ax1 - minGap) - tx1, H = baseRect.H },
                new RectBounds { X = ax2 + minGap, Y = ty1, W = tx2 - (ax2 + minGap), H = baseRect.H },
                new RectBounds { X = tx1, Y = ty1, W = baseRect.W, H = (ay1 - minGap) - ty1 },
                new RectBounds { X = tx1, Y = ay2 + minGap, W = baseRect.W, H = ty2 - (ay2 + minGap) }
            };

            RectBounds best = null;
            double bestScore = -1.0;
            for (int i = 0; i < cands.Length; i++)
            {
                RectBounds c = cands[i];
                if (c.W < 120f || c.H < 120f) continue;
                int cnt = 0;
                if (slots != null)
                {
                    for (int s = 0; s < slots.Count; s++)
                    {
                        if (IsPointInRect(slots[s].X, slots[s].Y, c)) cnt++;
                    }
                }
                double score = cnt * 1000000.0 + ((double)c.W * c.H);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = c;
                }
            }
            return best;
        }

        private static RectBounds IntersectRects(RectBounds a, RectBounds b)
        {
            if (a == null) return null;
            if (b == null) return a;
            float x1 = Math.Max(a.X, b.X);
            float y1 = Math.Max(a.Y, b.Y);
            float x2 = Math.Min(a.X + a.W, b.X + b.W);
            float y2 = Math.Min(a.Y + a.H, b.Y + b.H);
            if (x2 <= x1 || y2 <= y1) return null;
            return new RectBounds { X = x1, Y = y1, W = x2 - x1, H = y2 - y1 };
        }

        private static bool IsPointInRect(float x, float y, RectBounds r)
        {
            return r != null && x >= r.X && x <= r.X + r.W && y >= r.Y && y <= r.Y + r.H;
        }

        public static float DistanceToRect(float x, float y, RectBounds r)
        {
            if (r == null) return float.MaxValue;
            float cx = Math.Max(r.X, Math.Min(x, r.X + r.W));
            float cy = Math.Max(r.Y, Math.Min(y, r.Y + r.H));
            float dx = x - cx;
            float dy = y - cy;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        public static void ClampPointToRect(ref float x, ref float y, RectBounds rect, float margin)
        {
            if (rect == null || rect.W <= 0f || rect.H <= 0f) return;
            float mx = Math.Min(margin, rect.W * 0.2f);
            float my = Math.Min(margin, rect.H * 0.2f);
            float minX = rect.X + mx;
            float maxX = rect.X + rect.W - mx;
            float minY = rect.Y + my;
            float maxY = rect.Y + rect.H - my;
            if (x < minX) x = minX;
            if (x > maxX) x = maxX;
            if (y < minY) y = minY;
            if (y > maxY) y = maxY;
        }

        public static void EnsureInsideRectAndSpaced(PlaceholderSlot slot, RectBounds rect, List<float[]> usedPts, float margin, float minSpacing)
        {
            if (slot == null) return;
            if (rect != null && rect.W > 0f && rect.H > 0f)
            {
                float origX = slot.X;
                float origY = slot.Y;
                ClampPointToRect(ref slot.X, ref slot.Y, rect, margin);
                bool tooClose = false;
                float minSq = minSpacing * minSpacing;
                foreach (float[] p in usedPts)
                {
                    float dx = slot.X - p[0];
                    float dy = slot.Y - p[1];
                    if (dx * dx + dy * dy < minSq) { tooClose = true; break; }
                }
                if (tooClose)
                {
                    float startX = rect.X + margin;
                    float endX = rect.X + rect.W - margin;
                    float startY = rect.Y + margin;
                    float endY = rect.Y + rect.H - margin;
                    float step = Math.Max(12f, minSpacing);
                    for (float ry = startY; ry <= endY; ry += step)
                    {
                        for (float rx = startX; rx <= endX; rx += step)
                        {
                            bool ok = true;
                            foreach (float[] p in usedPts)
                            {
                                float dx = rx - p[0];
                                float dy = ry - p[1];
                                if (dx * dx + dy * dy < minSq) { ok = false; break; }
                            }
                            if (ok)
                            {
                                slot.X = rx;
                                slot.Y = ry;
                                break;
                            }
                        }
                        if (slot.X != origX || slot.Y != origY) break;
                    }
                }
                float shiftX = slot.X - origX;
                float shiftY = slot.Y - origY;
                if (Math.Abs(shiftX) > 0.01f || Math.Abs(shiftY) > 0.01f)
                {
                    for (int i = 0; i < slot.HumanOffsets.Count; i++)
                    {
                        slot.HumanOffsets[i][0] += shiftX;
                        slot.HumanOffsets[i][1] += shiftY;
                    }
                }
            }
        }

        public static float[] ComputeSupportSpawnPoint(string territory)
        {
            string[] p = (territory ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            float x = 1000f, y = 200f;
            if (p.Length >= 4)
            {
                float tx, ty, tw;
                if (float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out tx) &&
                    float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out ty) &&
                    float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out tw))
                {
                    x = tx + tw * 0.5f;
                    y = Math.Max(50f, ty - 200f);
                }
            }
            return new[] { x, y };
        }

        public static float[] ParsePoint(string text)
        {
            string[] p = (text ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            float x = 1000f, y = 1000f;
            if (p.Length >= 2)
            {
                float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x);
                float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y);
            }
            return new[] { x, y };
        }

        public static string FormatPoint(float x, float y)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0.###} {1:0.###}", x, y);
        }

        private static string GetSlotFamily(string classification)
        {
            return GetSlotFamily(classification, null);
        }

        private static string GetSlotFamily(string classification, string fullName)
        {
            string c = (classification ?? string.Empty).Trim().ToUpperInvariant();
            if (c == "DETACHMENT" || c == "HUMAN" || c == "INFANTRY") return "INFANTRY";
            if (c == "TANKS" || c == "TANK" || c == "SPG" || c == "ARMOREDCAR" || c == "CAR" || c == "APC" || c == "TRUCK") return "ARMOR";
            if (c == "FLAK" && CampaignEngine.IsMotorizedAaPath(fullName)) return "ARMOR";
            if (c == "ARTILLERY" || c == "HOWITZER" || c == "FLAK" || c == "MORTAR" || c == "HMG") return "GUN";
            return "OTHER";
        }

        private static bool IsRearGun(string classification)
        {
            string c = (classification ?? string.Empty).Trim().ToUpperInvariant();
            return c == "HOWITZER" || c == "MORTAR" || c == "ARTILLERY";
        }

        private static string ChildInner(XmlElement parent, string name)
        {
            foreach (XmlNode n in parent.ChildNodes)
            {
                XmlElement el = n as XmlElement;
                if (el != null && string.Equals(el.Name, name, StringComparison.OrdinalIgnoreCase))
                    return (el.InnerText ?? string.Empty).Trim();
            }
            return string.Empty;
        }
    }
}
