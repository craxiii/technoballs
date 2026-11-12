using System;

namespace Techno.Models
{
    public enum StaffStatus
    {
        Valid,
        ExpiringSoon,
        Expired
    }

    public static class RosterRulesEngine
    {
        private static readonly TimeSpan ExpiringThreshold = TimeSpan.FromDays(90);

        // Validity Recurrent Intervals (in Days) from 'Validity' Sheet
        public const int COMPETENCY_DAYS = 730;             // 2 Years
        public const int AIRCRAFT_GENERAL_DAYS = 730;       // Level 1 (2 Years)
        public const int LINE_MAINTENANCE_DAYS = 730;       // Level 2 (2 Years)
        public const int ENGINE_DIFF_DAYS = 1095;           // Level 3 (3 Years)
        public const int EGR_DAYS = 730;                    // Level 5 (2 Years)
        public const int HUMAN_FACTORS_DAYS = 365;          // 1 Year
        public const int SMS_DAYS = 365;                    // 1 Year
        public const int PCAR_DAYS = 365;                   // 1 Year
        public const int QMS_DAYS = 365;                    // 1 Year
        public const int INSPECTION_RII_DAYS = 1095;        // 3 Years

        /// <summary>
        /// Evaluates overall eligibility by calculating (Completion Date + Validity Days) against referenceDate.
        /// </summary>
        public static (bool IsEligibleForDuty, bool CanWorkCertifyingRole, StaffStatus Status, string StatusTag) EvaluateStaff(StaffQualification staff, DateTime referenceDate)
        {
            // 1. Check 4 Core Non-CS Requirements (Competency, Human Factors, SMS, PCAR)
            bool nonCsValid = IsValid(staff.CompetencyAssessmentDate, COMPETENCY_DAYS, referenceDate) &&
                               IsValid(staff.HumanFactorsDate, HUMAN_FACTORS_DAYS, referenceDate) &&
                               IsValid(staff.SmsDate, SMS_DAYS, referenceDate) &&
                               IsValid(staff.PcarDate, PCAR_DAYS, referenceDate);

            if (!nonCsValid)
            {
                return (IsEligibleForDuty: false, CanWorkCertifyingRole: false, StaffStatus.Expired, "• EXPIRED");
            }

            // 2. Check Authorization-Specific Endorsements
            bool authTrainingValid = staff.Authorization switch
            {
                "EGR" => IsValid(staff.EngineGroundRunDate, EGR_DAYS, referenceDate),
                "IA" => IsValid(staff.ManagementSystemDate, QMS_DAYS, referenceDate) &&
                         IsValid(staff.IndependentInspectionDate, INSPECTION_RII_DAYS, referenceDate),
                "MR" => IsValid(staff.LineMaintenanceDate, LINE_MAINTENANCE_DAYS, referenceDate),
                "RTS" => IsValid(staff.AircraftGeneralDate, AIRCRAFT_GENERAL_DAYS, referenceDate),
                _ => true
            };

            if (!authTrainingValid)
            {
                return (IsEligibleForDuty: true, CanWorkCertifyingRole: false, StaffStatus.Expired, "• EXPIRED");
            }

            // 3. Check 90-Day Expiring Threshold Across All Items
            bool isExpiringSoon = IsExpiringSoon(staff.CompetencyAssessmentDate, COMPETENCY_DAYS, referenceDate) ||
                                  IsExpiringSoon(staff.HumanFactorsDate, HUMAN_FACTORS_DAYS, referenceDate) ||
                                  IsExpiringSoon(staff.SmsDate, SMS_DAYS, referenceDate) ||
                                  IsExpiringSoon(staff.PcarDate, PCAR_DAYS, referenceDate) ||
                                  IsExpiringSoon(staff.AircraftGeneralDate, AIRCRAFT_GENERAL_DAYS, referenceDate) ||
                                  IsExpiringSoon(staff.LineMaintenanceDate, LINE_MAINTENANCE_DAYS, referenceDate) ||
                                  IsExpiringSoon(staff.EngineGroundRunDate, EGR_DAYS, referenceDate) ||
                                  IsExpiringSoon(staff.ManagementSystemDate, QMS_DAYS, referenceDate) ||
                                  IsExpiringSoon(staff.IndependentInspectionDate, INSPECTION_RII_DAYS, referenceDate);

            if (isExpiringSoon)
            {
                return (IsEligibleForDuty: true, CanWorkCertifyingRole: true, StaffStatus.ExpiringSoon, "• EXPIRING SOON");
            }

            return (IsEligibleForDuty: true, CanWorkCertifyingRole: true, StaffStatus.Valid, "");
        }

        private static bool IsValid(DateTime? completionDate, int validityDays, DateTime refDate)
        {
            if (!completionDate.HasValue) return false;
            DateTime expiryDate = completionDate.Value.AddDays(validityDays);
            return expiryDate >= refDate;
        }

        private static bool IsExpiringSoon(DateTime? completionDate, int validityDays, DateTime refDate)
        {
            if (!completionDate.HasValue) return false;
            DateTime expiryDate = completionDate.Value.AddDays(validityDays);
            return expiryDate >= refDate && (expiryDate - refDate) <= ExpiringThreshold;
        }
    }
}