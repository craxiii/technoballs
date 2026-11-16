using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Techno.Models;

namespace Techno.Services
{
    public class ShiftValidationEngine
    {
        public static readonly Dictionary<string, int> RoleRequirements = new()
        {
            { "IA", 1 },
            { "EGR", 2 },
            { "RTS", 1 },
            { "MR", 3 },
            { "MS", 3 },
            { "NCS", 5 }
        };

        private static readonly string[] ShiftOrder = { "Morning", "Afternoon", "Night" };

        public static bool IsMechanicExpired(MechanicRosterRow m)
        {
            return m.IsCoreExpired ||
                   (!string.IsNullOrWhiteSpace(m.QualificationStatus) &&
                    m.QualificationStatus.Contains("EXPIRED", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsWorkingShift(string? shift)
        {
            return !string.IsNullOrWhiteSpace(shift) &&
                   !shift.Equals("Off", StringComparison.OrdinalIgnoreCase) &&
                   !shift.Equals("Training", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsDutyDay(string? shift)
        {
            return !string.IsNullOrWhiteSpace(shift) &&
                   !shift.Equals("Off", StringComparison.OrdinalIgnoreCase);
        }

        public static Dictionary<string, int> GetRoleCountsForShift(
            IEnumerable<MechanicRosterRow> mechanics,
            int dayIdx,
            string shiftType)
        {
            var roleCounts = new Dictionary<string, int>
            {
                { "IA", 0 }, { "EGR", 0 }, { "RTS", 0 }, { "MR", 0 }, { "MS", 0 }, { "NCS", 0 }
            };

            foreach (var m in mechanics)
            {
                if (!m.Days[dayIdx].SelectedShift.Equals(shiftType, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (m.QualificationStatus == "VALID" || m.QualificationStatus == "EXPIRING_SOON")
                {
                    if (roleCounts.ContainsKey(m.PrimaryRole))
                        roleCounts[m.PrimaryRole]++;
                }
                else if (m.QualificationStatus == "EXPIRED" && !m.IsCoreExpired && m.PrimaryRole != "NCS")
                {
                    roleCounts["NCS"]++;
                }
            }

            return roleCounts;
        }

        public static void EvaluateWeeklyCoverage(
            List<MechanicRosterRow> mechanics,
            ObservableCollection<DayCoverage> weekDays,
            out List<string> warnings)
        {
            warnings = new List<string>();

            for (int dayIdx = 0; dayIdx < 7; dayIdx++)
            {
                var day = weekDays[dayIdx];

                EvaluateShift(mechanics, dayIdx, "Morning", day);
                EvaluateShift(mechanics, dayIdx, "Afternoon", day);
                EvaluateShift(mechanics, dayIdx, "Night", day);

                UpdateShiftOptionAvailability(mechanics, dayIdx);
            }

            // 1. Expired technician assignment checks
            foreach (var m in mechanics.Where(IsMechanicExpired))
            {
                for (int d = 0; d < 7; d++)
                {
                    string shift = m.Days[d].SelectedShift;
                    if (IsWorkingShift(shift))
                    {
                        warnings.Add($"{m.FullName} ({m.PrimaryRole}) is expired but scheduled on {shift} ({weekDays[d].DayName} {weekDays[d].DayNumber}).");
                    }
                }
            }

            // 2. Aviation fatigue & turnaround checks
            foreach (var m in mechanics)
            {
                // Check Night -> Morning quick turnarounds on consecutive days
                for (int d = 0; d < 6; d++)
                {
                    string todayShift = m.Days[d].SelectedShift;
                    string nextShift = m.Days[d + 1].SelectedShift;

                    if (todayShift.Equals("Night", StringComparison.OrdinalIgnoreCase) &&
                        nextShift.Equals("Morning", StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add(
                            $"Quick turnaround (insufficient rest): {m.FullName} ({m.PrimaryRole}) has Night ({weekDays[d].DayName} {weekDays[d].DayNumber}) → Morning ({weekDays[d + 1].DayName} {weekDays[d + 1].DayNumber}).");
                    }
                }

                // Check 6 or 7 consecutive duty days without a rest day
                int currentStreak = 0;
                int maxStreak = 0;
                for (int d = 0; d < 7; d++)
                {
                    if (IsDutyDay(m.Days[d].SelectedShift))
                    {
                        currentStreak++;
                        if (currentStreak > maxStreak)
                            maxStreak = currentStreak;
                    }
                    else
                    {
                        currentStreak = 0;
                    }
                }

                if (maxStreak >= 6)
                {
                    warnings.Add(
                        $"Fatigue risk: {m.FullName} ({m.PrimaryRole}) is scheduled for {maxStreak} consecutive duty days without an Off day.");
                }
            }
        }

        private static void EvaluateShift(
            List<MechanicRosterRow> mechanics,
            int dayIdx,
            string shiftType,
            DayCoverage day)
        {
            var roleCounts = GetRoleCountsForShift(mechanics, dayIdx, shiftType);

            int totalCount = roleCounts.Values.Sum();
            bool isCompliant = totalCount == 15 && RoleRequirements.All(req => roleCounts[req.Key] >= req.Value);
            string countText = $"{totalCount}/15";

            if (shiftType == "Morning")
            {
                day.MorningCoverageText = countText;
                day.IsMorningCompliant = isCompliant;
            }
            else if (shiftType == "Afternoon")
            {
                day.AfternoonCoverageText = countText;
                day.IsAfternoonCompliant = isCompliant;
            }
            else if (shiftType == "Night")
            {
                day.NightCoverageText = countText;
                day.IsNightCompliant = isCompliant;
            }
        }

        private static void UpdateShiftOptionAvailability(List<MechanicRosterRow> mechanics, int dayIdx)
        {
            var counts = new Dictionary<(string shift, string role), int>();

            foreach (var st in ShiftOrder)
            {
                foreach (var role in RoleRequirements.Keys)
                {
                    counts[(st, role)] = 0;
                }
            }

            foreach (var m in mechanics)
            {
                string s = m.Days[dayIdx].SelectedShift;
                if (IsWorkingShift(s) && counts.ContainsKey((s, m.PrimaryRole)))
                {
                    if (!IsMechanicExpired(m))
                    {
                        counts[(s, m.PrimaryRole)]++;
                    }
                }
            }

            foreach (var m in mechanics)
            {
                var dayShift = m.Days[dayIdx];
                string[] baseOptions = { "Morning", "Afternoon", "Night", "Off" };

                if (dayShift.Options.Count == 0)
                {
                    foreach (var optName in baseOptions)
                    {
                        dayShift.Options.Add(new ShiftOption { Name = optName, IsEnabled = true });
                    }
                    dayShift.Options.Add(new ShiftOption { Name = "Training", IsEnabled = false });
                }
                else if (!dayShift.Options.Any(o => o.Name.Equals("Training", StringComparison.OrdinalIgnoreCase)))
                {
                    dayShift.Options.Add(new ShiftOption { Name = "Training", IsEnabled = false });
                }

                bool expired = IsMechanicExpired(m);

                foreach (var opt in dayShift.Options)
                {
                    bool enabled = true;

                    if (expired)
                    {
                        enabled = opt.Name.Equals("Off", StringComparison.OrdinalIgnoreCase);
                    }
                    else if (opt.Name.Equals("Training", StringComparison.OrdinalIgnoreCase))
                    {
                        enabled = false;
                    }
                    else if (!opt.Name.Equals("Off", StringComparison.OrdinalIgnoreCase))
                    {
                        int req = RoleRequirements.TryGetValue(m.PrimaryRole, out int r) ? r : 15;
                        int currentAssigned = counts.TryGetValue((opt.Name, m.PrimaryRole), out int c) ? c : 0;

                        if (currentAssigned >= req && dayShift.SelectedShift != opt.Name)
                        {
                            enabled = false;
                        }
                    }

                    opt.IsEnabled = enabled;
                }
            }
        }

        /// <summary>
        /// Automatically fills open Morning, Afternoon, and Night role slots while preserving
        /// existing shifts/Training blocks, skipping expired staff, enforcing rest rules,
        /// and balancing weekly workload evenly.
        /// </summary>
        public static int AutoFillOpenSlots(List<MechanicRosterRow> mechanics)
        {
            int slotsFilled = 0;

            for (int dayIdx = 0; dayIdx < 7; dayIdx++)
            {
                foreach (var shiftType in ShiftOrder)
                {
                    var currentCounts = GetRoleCountsForShift(mechanics, dayIdx, shiftType);

                    foreach (var kvp in RoleRequirements)
                    {
                        string role = kvp.Key;
                        int required = kvp.Value;
                        int needed = required - (currentCounts.TryGetValue(role, out int assigned) ? assigned : 0);

                        while (needed > 0)
                        {
                            var candidate = mechanics
                                .Where(m => !IsMechanicExpired(m)
                                         && m.PrimaryRole.Equals(role, StringComparison.OrdinalIgnoreCase)
                                         && m.Days[dayIdx].SelectedShift.Equals("Off", StringComparison.OrdinalIgnoreCase)
                                         && CanAssignWithoutFatigue(m, dayIdx, shiftType))
                                .OrderBy(m => m.Days.Count(d => IsDutyDay(d.SelectedShift)))
                                .ThenBy(m => m.Days.Count(d => d.SelectedShift.Equals(shiftType, StringComparison.OrdinalIgnoreCase)))
                                .ThenBy(m => m.UserId)
                                .FirstOrDefault();

                            if (candidate == null)
                                break;

                            candidate.Days[dayIdx].SelectedShift = shiftType;
                            slotsFilled++;
                            needed--;
                        }
                    }
                }
            }

            return slotsFilled;
        }

        public static bool CanAssignWithoutFatigue(MechanicRosterRow m, int dayIdx, string shiftType)
        {
            // Prevent Night -> Morning quick turnaround from previous day
            if (shiftType.Equals("Morning", StringComparison.OrdinalIgnoreCase) && dayIdx > 0)
            {
                if (m.Days[dayIdx - 1].SelectedShift.Equals("Night", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            // Prevent Night -> Morning quick turnaround into next day (if next day already assigned)
            if (shiftType.Equals("Night", StringComparison.OrdinalIgnoreCase) && dayIdx < 6)
            {
                if (m.Days[dayIdx + 1].SelectedShift.Equals("Morning", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            // Cap consecutive working/duty days at 5 so at least 2 rest days are preserved per week
            int streak = 1;
            for (int left = dayIdx - 1; left >= 0 && IsDutyDay(m.Days[left].SelectedShift); left--)
            {
                streak++;
            }
            for (int right = dayIdx + 1; right < 7 && IsDutyDay(m.Days[right].SelectedShift); right++)
            {
                streak++;
            }

            return streak <= 5;
        }
    }
}