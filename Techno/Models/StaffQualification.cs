using System;

namespace Techno.Models
{
    public class StaffQualification
    {
        public string Name { get; set; } = string.Empty;              // Col A
        public string Authorization { get; set; } = string.Empty;     // Col B (MS, MR, RTS, EGR, IA)
        public string AmtLicenseNo { get; set; } = string.Empty;       // Col C (e.g. AMT-69420)

        // Completion / Issue Dates from Sheets (Cols D - M)
        public DateTime? CompetencyAssessmentDate { get; set; }      // Col D (730 days)
        public DateTime? AircraftGeneralDate { get; set; }          // Col E (730 days)
        public DateTime? LineMaintenanceDate { get; set; }          // Col F (730 days)
        public DateTime? EngineDiffDate { get; set; }               // Col G (1095 days)
        public DateTime? EngineGroundRunDate { get; set; }           // Col H (730 days)
        public DateTime? HumanFactorsDate { get; set; }             // Col I (365 days)
        public DateTime? SmsDate { get; set; }                      // Col J (365 days)
        public DateTime? PcarDate { get; set; }                     // Col K (365 days)
        public DateTime? ManagementSystemDate { get; set; }         // Col L (365 days)
        public DateTime? IndependentInspectionDate { get; set; }   // Col M (1095 days)
    }
}