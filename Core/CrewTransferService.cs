using System;
using System.Collections.Generic;

namespace ToWDynamicCampaign
{
    /// <summary>
    /// Manages individual crew/squad member slot initialization, cross-unit transfers,
    /// and intra-unit / cross-unit swaps while preserving veteran identity and statistics.
    /// </summary>
    public static class CrewTransferService
    {
        public static bool BackfillMissingCrewJobs(RosterUnit u, UnitCatalog catalog)
        {
            if (u == null || u.Crew == null || u.Crew.Count == 0) return false;
            UnitCatalogEntry info = catalog != null ? catalog.Find(u.FullName) : null;
            bool isDet = string.Equals(u.Classification, "detachment", StringComparison.OrdinalIgnoreCase);
            bool changed = false;
            for (int i = 0; i < u.Crew.Count; i++)
            {
                CrewMemberState m = u.Crew[i];
                if (m == null || !string.IsNullOrEmpty(m.Job)) continue;
                string job = string.Empty;
                if (info != null && info.CrewSlots != null && i < info.CrewSlots.Count && !string.IsNullOrEmpty(info.CrewSlots[i].Job))
                    job = info.CrewSlots[i].Job;
                else
                    job = isDet ? (i == 0 ? "commander" : "infantry") : (i == 0 ? "commander" : "loader");
                m.Job = job.ToLowerInvariant();
                changed = true;
            }
            return changed;
        }

        public static void EnsureCrewSlotsInitialized(RosterUnit u, UnitCatalog catalog, FactionConfig faction)
        {
            if (u == null) return;
            if (u.Crew == null) u.Crew = new List<CrewMemberState>();
            BackfillMissingCrewJobs(u, catalog);
            if (u.Crew.Count >= u.CurrentCrew) return;

            UnitCatalogEntry info = catalog != null ? catalog.Find(u.FullName) : null;
            bool isDet = string.Equals(u.Classification, "detachment", StringComparison.OrdinalIgnoreCase);
            string defaultHuman = isDet
                ? (faction != null ? faction.HumanUnitInf : "human/rus/infantry")
                : (faction != null ? faction.HumanUnitTank : "human/rus/tankman");

            for (int i = u.Crew.Count; i < u.CurrentCrew; i++)
            {
                string job = isDet ? "infantry" : (i == 0 ? "commander" : "loader");
                string hPath = defaultHuman;
                if (info != null && i < info.CrewSlots.Count)
                {
                    if (!string.IsNullOrEmpty(info.CrewSlots[i].Job)) job = info.CrewSlots[i].Job;
                    if (!string.IsNullOrEmpty(info.CrewSlots[i].HumanUnitPath) &&
                        faction != null &&
                        info.CrewSlots[i].HumanUnitPath.IndexOf("/" + faction.CountryCode + "/", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hPath = info.CrewSlots[i].HumanUnitPath;
                    }
                }
                u.Crew.Add(new CrewMemberState
                {
                    SlotIndex = i,
                    Job = job,
                    HumanUnitPath = hPath,
                    Alive = true,
                    IsFreshRecruit = true
                });
            }
        }

        public static bool TransferCrewMember(UnitCatalog units, FactionConfig playerFaction, RosterUnit fromUnit, CrewMemberState member, RosterUnit toUnit, out string message)
        {
            if (fromUnit == null || member == null || toUnit == null)
            {
                message = Loc.T("msg.transfer_invalid_sel");
                return false;
            }
            if (fromUnit == toUnit || string.Equals(fromUnit.Id, toUnit.Id, StringComparison.OrdinalIgnoreCase))
            {
                message = Loc.T("msg.transfer_same_unit");
                return false;
            }
            if (fromUnit.Crew == null || !fromUnit.Crew.Contains(member))
            {
                message = Loc.T("msg.transfer_member_missing");
                return false;
            }

            EnsureCrewSlotsInitialized(toUnit, units, playerFaction);
            if (toUnit.Crew.Count >= toUnit.MaxCrew || toUnit.CurrentCrew >= toUnit.MaxCrew)
            {
                message = Loc.F("msg.transfer_target_full",
                    toUnit.DisplayName, toUnit.CurrentCrew, toUnit.MaxCrew);
                return false;
            }

            string targetJob = PickNextOpenJob(toUnit, units, member.Job);
            fromUnit.Crew.Remove(member);
            member.Job = targetJob;
            toUnit.Crew.Add(member);

            ReindexAndSyncUnitCrew(fromUnit);
            ReindexAndSyncUnitCrew(toUnit);
            if (fromUnit.CurrentCrew <= 0) fromUnit.Deployed = false;

            message = Loc.F("msg.transfer_done",
                member.FullNameDisplay, fromUnit.DisplayName, toUnit.DisplayName, CrewReferenceData.JobLabelZh(member.Job));
            return true;
        }

        public static bool SwapCrewWithinUnit(RosterUnit unit, CrewMemberState memberA, CrewMemberState memberB, out string message)
        {
            if (unit == null || memberA == null || memberB == null)
            {
                message = Loc.T("msg.swap_inner_select");
                return false;
            }
            if (memberA == memberB)
            {
                message = Loc.T("msg.swap_inner_diff");
                return false;
            }
            if (unit.Crew == null)
            {
                message = Loc.T("msg.crew_uninit");
                return false;
            }
            int idxA = unit.Crew.IndexOf(memberA);
            int idxB = unit.Crew.IndexOf(memberB);
            if (idxA < 0 || idxB < 0)
            {
                message = Loc.T("msg.swap_inner_missing");
                return false;
            }

            string jobA = memberA.Job;
            string jobB = memberB.Job;
            unit.Crew[idxA] = memberB;
            unit.Crew[idxB] = memberA;
            memberA.Job = jobB;
            memberB.Job = jobA;

            ReindexAndSyncUnitCrew(unit);
            message = Loc.F("msg.swap_inner_done",
                unit.DisplayName, memberA.FullNameDisplay, memberB.FullNameDisplay);
            return true;
        }

        public static bool SwapCrewMembers(RosterUnit unitA, CrewMemberState memberA, RosterUnit unitB, CrewMemberState memberB, out string message)
        {
            if (unitA == null || memberA == null || unitB == null || memberB == null)
            {
                message = Loc.T("msg.swap_cross_select");
                return false;
            }
            if (unitA == unitB || string.Equals(unitA.Id, unitB.Id, StringComparison.OrdinalIgnoreCase))
            {
                return SwapCrewWithinUnit(unitA, memberA, memberB, out message);
            }
            if (unitA.Crew == null || unitB.Crew == null)
            {
                message = Loc.T("msg.crew_uninit");
                return false;
            }
            int idxA = unitA.Crew.IndexOf(memberA);
            int idxB = unitB.Crew.IndexOf(memberB);
            if (idxA < 0 || idxB < 0)
            {
                message = Loc.T("msg.swap_cross_missing");
                return false;
            }

            string jobA = memberA.Job;
            string jobB = memberB.Job;
            unitA.Crew[idxA] = memberB;
            unitB.Crew[idxB] = memberA;
            memberA.Job = jobB;
            memberB.Job = jobA;

            ReindexAndSyncUnitCrew(unitA);
            ReindexAndSyncUnitCrew(unitB);

            message = Loc.F("msg.swap_cross_done",
                memberA.FullNameDisplay, unitB.DisplayName, memberB.FullNameDisplay, unitA.DisplayName);
            return true;
        }

        private static string PickNextOpenJob(RosterUnit target, UnitCatalog catalog, string fallbackJob)
        {
            bool isDet = string.Equals(target.Classification, "detachment", StringComparison.OrdinalIgnoreCase);
            UnitCatalogEntry info = catalog != null ? catalog.Find(target.FullName) : null;
            if (info != null && info.CrewSlots.Count > 0)
            {
                HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (CrewMemberState m in target.Crew)
                    if (!string.IsNullOrEmpty(m.Job)) used.Add(m.Job);

                foreach (CrewSlotDef cs in info.CrewSlots)
                {
                    if (!string.IsNullOrEmpty(cs.Job) && !used.Contains(cs.Job))
                        return cs.Job;
                }
                return info.CrewSlots[Math.Min(target.Crew.Count, info.CrewSlots.Count - 1)].Job;
            }
            return isDet ? "infantry" : (!string.IsNullOrEmpty(fallbackJob) ? fallbackJob : "loader");
        }

        private static void ReindexAndSyncUnitCrew(RosterUnit u)
        {
            if (u.Crew == null) u.Crew = new List<CrewMemberState>();
            for (int i = 0; i < u.Crew.Count; i++)
                u.Crew[i].SlotIndex = i;
            u.CurrentCrew = Math.Min(u.MaxCrew, u.Crew.Count);
            u.LeadPersonName = string.Empty;
            foreach (CrewMemberState m in u.Crew)
            {
                if (!m.IsFreshRecruit && !string.IsNullOrEmpty(m.FirstName))
                {
                    u.LeadPersonName = m.FullNameDisplay;
                    break;
                }
            }
        }
    }
}
