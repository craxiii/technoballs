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

            foreach (var m in mechanics.Where(m => m.QualificationStatus == "EXPIRED"))
            {
                for (int d = 0; d < 7; d++)
                {
                    if (m.Days[d].SelectedShift != "Off")
                    {
                        warnings.Add($"{m.FullName} ({m.PrimaryRole}) is expired but scheduled on {weekDays[d].DayName} {weekDays[d].DayNumber}.");
                    }
                }
            }
        }

        private static void EvaluateShift(
            List<MechanicRosterRow> mechanics,
            int dayIdx,
            string shiftType,
            DayCoverage day)
        {
            var assigned = mechanics.Where(m => m.Days[dayIdx].SelectedShift == shiftType).ToList();

            var roleCounts = new Dictionary<string, int>
            {
                { "IA", 0 }, { "EGR", 0 }, { "RTS", 0 }, { "MR", 0 }, { "MS", 0 }, { "NCS", 0 }
            };

            foreach (var m in assigned)
            {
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
            string[] shiftTypes = { "Morning", "Afternoon", "Night" };
            var counts = new Dictionary<(string shift, string role), int>();

            foreach (var st in shiftTypes)
            {
                foreach (var role in RoleRequirements.Keys)
                {
                    counts[(st, role)] = 0;
                }
            }

            foreach (var m in mechanics)
            {
                string s = m.Days[dayIdx].SelectedShift;
                if (s != "Off" && counts.ContainsKey((s, m.PrimaryRole)))
                {
                    if (!m.IsCoreExpired)
                    {
                        counts[(s, m.PrimaryRole)]++;
                    }
                }
            }

            foreach (var m in mechanics)
            {
                var dayShift = m.Days[dayIdx];
                string[] allOptions = { "Morning", "Afternoon", "Night", "Off" };

                if (dayShift.Options.Count == 0)
                {
                    foreach (var optName in allOptions)
                    {
                        dayShift.Options.Add(new ShiftOption { Name = optName, IsEnabled = true });
                    }
                }

                foreach (var opt in dayShift.Options)
                {
                    bool enabled = true;

                    if (m.IsCoreExpired)
                    {
                        enabled = (opt.Name == "Off");
                    }
                    else if (opt.Name != "Off")
                    {
                        int req = RoleRequirements.TryGetValue(m.PrimaryRole, out int r) ? r : 15;
                        int currentAssigned = counts[(opt.Name, m.PrimaryRole)];

                        if (currentAssigned >= req && dayShift.SelectedShift != opt.Name)
                        {
                            enabled = false;
                        }
                    }

                    opt.IsEnabled = enabled;
                }
            }
        }
    }
}