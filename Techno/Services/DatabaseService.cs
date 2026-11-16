using System;
using System.Collections.Generic;
using System.Configuration;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Techno.Models;

namespace Techno.Services
{
    public record ForecastKpiRawItem(
        int UserId,
        DateTime ExpiryDate,
        string Title,
        string Status,
        DateTime? TrainingDate);

    public record ForecastRawRecord(
        int UserId,
        int QualificationId,
        string PersonName,
        string CertTitle,
        string CertSubnote,
        DateTime ExpiryDate,
        int ShiftImpact,
        string StatusText,
        DateTime? TrainingDate,
        int DurationDays);

    public class TrainingCatalogRuleItem
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int ExpirationDays { get; set; } = 730;
        public int DurationDays { get; set; } = 2;
        public string Description { get; set; } = string.Empty;
        public string RequiredRoles { get; set; } = "All Technical Staff";
        public List<string> RoleCodes { get; set; } = new();

        public bool IsExternalLicence =>
            Name.Contains("licence", StringComparison.OrdinalIgnoreCase)
            || Name.Contains("license", StringComparison.OrdinalIgnoreCase)
            || Name.Contains("caap", StringComparison.OrdinalIgnoreCase)
            || Code.Contains("caap", StringComparison.OrdinalIgnoreCase);

        public string CategoryLabel => IsExternalLicence ? "CAAP Licence" : "Internal";

        public string ValidityDisplay
        {
            get
            {
                if (ExpirationDays <= 0) return "No expiry";
                if (ExpirationDays % 365 == 0)
                {
                    int years = ExpirationDays / 365;
                    return $"{years} yr{(years == 1 ? "" : "s")} ({ExpirationDays}d)";
                }
                if (ExpirationDays % 30 == 0)
                {
                    int months = ExpirationDays / 30;
                    return $"{months} mo{(months == 1 ? "" : "s")} ({ExpirationDays}d)";
                }
                return $"{ExpirationDays} days";
            }
        }

        public string DurationDisplay => IsExternalLicence
            ? "CAAP Renewal"
            : $"{DurationDays} day{(DurationDays == 1 ? "" : "s")}";

        public string SubnoteDisplay => !string.IsNullOrWhiteSpace(Description)
            ? Description.Trim()
            : IsExternalLicence
                ? "External renewal with CAAP (not booked internally)"
                : string.Empty;
    }

    public class MechanicShiftItem
    {
        public DateTime WorkDate { get; set; }
        public string DayName => WorkDate.ToString("ddd").ToUpperInvariant();
        public string DayNumber => WorkDate.Day.ToString();
        public string FullDateText => WorkDate.ToString("MMMM d, yyyy");
        public string ShiftType { get; set; } = "Off";
        public string ShiftHours => ShiftType switch
        {
            "Morning" => "06:00 AM – 02:00 PM",
            "Afternoon" => "02:00 PM – 10:00 PM",
            "Night" => "10:00 PM – 06:00 AM",
            "Training" => "Scheduled Recurrent Training",
            _ => "Scheduled Rest Day"
        };
        public bool IsWorkingShift => !ShiftType.Equals("Off", StringComparison.OrdinalIgnoreCase);
        public bool IsCurrentMonth { get; set; } = true;
        public bool IsToday => WorkDate.Date == DateTime.Today;
    }

    public class QualificationCatalogItem
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int ExpirationDays { get; set; } = 730;
        public string DisplayLabel => $"{Code} — {Name}";
    }

    public class TrainingCourseOptionItem
    {
        public int QualificationId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int DurationDays { get; set; } = 2;
        public DateTime ExpiryDate { get; set; }
        public int DaysLeft { get; set; }

        public string DisplayText
        {
            get
            {
                if (DaysLeft < 0)
                    return $"{Code} – {Name} ({Math.Abs(DaysLeft)} days overdue)";
                if (DaysLeft == 0)
                    return $"{Code} – {Name} (Expires today)";
                return $"{Code} – {Name} ({DaysLeft} day{(DaysLeft == 1 ? "" : "s")} left)";
            }
        }

        public override string ToString() => DisplayText;
    }

    public class MechanicTrainingRequestRow
    {
        public int Id { get; set; }
        public int QualificationId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string CourseName { get; set; } = string.Empty;
        public DateTime PreferredStartDate { get; set; }
        public int DurationDays { get; set; } = 2;
        public int AffectedShiftsCount { get; set; }
        public string Status { get; set; } = "PENDING";
        public string? ReviewerNote { get; set; }
        public DateTime SubmittedAt { get; set; }
        public DateTime? ReviewedAt { get; set; }

        public string MetaSuffix => $" ({Code}, {PreferredStartDate:dd MMM yyyy})";
        public bool HasReviewerNote => !string.IsNullOrWhiteSpace(ReviewerNote);
        public bool IsPending => Status.Equals("PENDING", StringComparison.OrdinalIgnoreCase);

        public DateTime EndDate => PreferredStartDate.AddDays(Math.Max(1, DurationDays) - 1);
        public string CourseHeader => $"{Code} — {CourseName}";
        public string DateRangeText => DurationDays <= 1
            ? $"{PreferredStartDate:dd MMM yyyy}"
            : $"{PreferredStartDate:dd MMM yyyy} – {EndDate:dd MMM yyyy}";
        public string DurationText => $"{DurationDays} day{(DurationDays == 1 ? "" : "s")}";
        public string SubmittedAtText => SubmittedAt.ToString("dd MMM yyyy, hh:mm tt");
        public string ReviewedAtText => ReviewedAt.HasValue
            ? ReviewedAt.Value.ToString("dd MMM yyyy, hh:mm tt")
            : "Awaiting manager review";

        public string ShiftImpactDetailText => Status.ToUpperInvariant() switch
        {
            "APPROVED" => $"{AffectedShiftsCount} rostered shift{(AffectedShiftsCount == 1 ? "" : "s")} changed to Training",
            "REJECTED" => "No roster shifts were modified",
            _ => $"{AffectedShiftsCount} rostered shift{(AffectedShiftsCount == 1 ? "" : "s")} will change to Training upon approval"
        };

        public string DecisionNoteDisplay => !string.IsNullOrWhiteSpace(ReviewerNote)
            ? ReviewerNote!
            : Status.ToUpperInvariant() switch
            {
                "APPROVED" => "Approved by manager and added to your training schedule.",
                "REJECTED" => "Declined by manager.",
                _ => "Awaiting manager review and training date confirmation."
            };
    }

    public class PendingTrainingRequestItem
    {
        public int RequestId { get; set; }
        public int UserId { get; set; }
        public string MechanicName { get; set; } = string.Empty;
        public string EmployeeCode { get; set; } = string.Empty;
        public string PrimaryRole { get; set; } = "AMT";
        public int QualificationId { get; set; }
        public string CourseCode { get; set; } = string.Empty;
        public string CourseName { get; set; } = string.Empty;
        public int DurationDays { get; set; } = 2;
        public DateTime PreferredStartDate { get; set; }
        public DateTime SubmittedAt { get; set; }
        public DateTime? CurrentExpiryDate { get; set; }
        public int AffectedShiftsCount { get; set; }

        public string LeftSubline => $"{CourseCode} • Requested {SubmittedAt:dd MMM}";
        public string HeaderSubline => $"{CourseName} ({CourseCode}) • {EmployeeCode} • {PrimaryRole}";
        public string SubmittedFullText => $"Requested on {SubmittedAt:dd MMM yyyy}";
        public string DurationText => $"{DurationDays} day{(DurationDays == 1 ? "" : "s")}";
        public string ShiftImpactText => $"{AffectedShiftsCount} rostered shift{(AffectedShiftsCount == 1 ? "" : "s")} will change to Training";
        public string ExpiryContextText
        {
            get
            {
                if (!CurrentExpiryDate.HasValue) return "No expiry date recorded";
                int days = (CurrentExpiryDate.Value.Date - DateTime.Today).Days;
                return days < 0
                    ? $"Expired on {CurrentExpiryDate.Value:dd MMM yyyy} ({Math.Abs(days)}d overdue)"
                    : $"Expires on {CurrentExpiryDate.Value:dd MMM yyyy} ({days}d left)";
            }
        }
    }

    public class MechanicCertificateRow
    {
        public int QualificationId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string CourseName { get; set; } = string.Empty;
        public DateTime? IssuedDate { get; set; }
        public DateTime? ExpiryDate { get; set; }
        public string IssuedText => IssuedDate.HasValue ? IssuedDate.Value.ToString("dd MMM yyyy") : "—";
        public string ExpiryText => ExpiryDate.HasValue ? ExpiryDate.Value.ToString("dd MMM yyyy") : "—";
        public string StatusPillText { get; set; } = "NOT SET";
        public string StatusCategory { get; set; } = "Missing";
        public bool HasPendingApproval { get; set; }
    }

    public class MechanicSubmissionRow
    {
        public int Id { get; set; }
        public string SubmissionType { get; set; } = "Certificate upload";
        public string Code { get; set; } = string.Empty;
        public string CourseName { get; set; } = string.Empty;
        public DateTime SubmittedAt { get; set; }
        public string ApprovalStatus { get; set; } = "PENDING";
        public string? ReviewerNote { get; set; }
        public string DescriptionText => $"{SubmissionType} • {CourseName} ({Code}, {SubmittedAt:dd MMM yyyy})";
        public bool HasReviewerNote => !string.IsNullOrWhiteSpace(ReviewerNote);
    }

    public class PendingCertificateItem
    {
        public int SubmissionId { get; set; }
        public int UserId { get; set; }
        public string MechanicName { get; set; } = string.Empty;
        public string EmployeeCode { get; set; } = string.Empty;
        public int QualificationId { get; set; }
        public string CourseCode { get; set; } = string.Empty;
        public string CourseName { get; set; } = string.Empty;
        public int ExpirationDays { get; set; } = 730;
        public string FileName { get; set; } = string.Empty;
        public string FileBase64 { get; set; } = string.Empty;
        public DateTime SubmittedAt { get; set; }

        public string ExtractedName { get; set; } = "—";
        public string ExtractedCertId { get; set; } = "—";
        public string ExtractedSerial { get; set; } = "—";
        public DateTime? ExtractedCompletionDate { get; set; }
        public DateTime? CalculatedValidUntil { get; set; }

        public string CheckNameStatus { get; set; } = "—";
        public string CheckCertIdStatus { get; set; } = "—";
        public string CheckSerialStatus { get; set; } = "—";
        public string CheckCompletionStatus { get; set; } = "—";
        public string CheckValidUntilStatus { get; set; } = "—";

        public string VerificationBadge { get; set; } = "COULD NOT READ";
        public string VerificationSummary { get; set; } = string.Empty;
        public DateTime? PreviousExpiryDate { get; set; }
        public int FlaggedShiftsCount { get; set; }

        public string LeftSubline => $"{CourseCode} • Uploaded {SubmittedAt:dd MMM}";
        public string HeaderSubline => $"{CourseName} ({CourseCode}) • {EmployeeCode}";
        public string UploadedFullText => $"Uploaded on {SubmittedAt:dd MMM yyyy}";
        public string CompletionDateText => ExtractedCompletionDate.HasValue ? ExtractedCompletionDate.Value.ToString("dd MMM yyyy") : "Not read";
        public string ValidUntilText => CalculatedValidUntil.HasValue ? CalculatedValidUntil.Value.ToString("dd MMM yyyy") : "Pending";
        public string PreviousExpiryText => PreviousExpiryDate.HasValue ? $"Previous expiry: {PreviousExpiryDate.Value:dd MMM yyyy}" : "No previous record";
        public string IntervalText => ExpirationDays % 365 == 0
            ? $"{ExpirationDays / 365} year{(ExpirationDays == 365 ? "" : "s")} ({ExpirationDays} days), per catalog"
            : $"{ExpirationDays} days, per catalog interval";

        public string BadgeCategory => VerificationBadge switch
        {
            "ALL CHECKS PASSED" => "Passed",
            "COULD NOT READ" => "Failed",
            _ => "Warning"
        };
    }

    public class VerificationComparisonRow
    {
        public string FieldName { get; set; } = string.Empty;
        public string CertificateValue { get; set; } = string.Empty;
        public string CheckResult { get; set; } = string.Empty;
        public string SystemRecord { get; set; } = string.Empty;
        public string CheckState => CheckResult.StartsWith("✓") ? "Pass"
                                  : CheckResult.StartsWith("✕") ? "Fail"
                                  : "Warn";
    }

    public class DatabaseService
    {
        private readonly string _connectionString;
        private HashSet<(string Table, string Column)>? _schemaColumns;
        private bool _trainingSchemaEnsured;

        public DatabaseService()
        {
            _connectionString = ConfigurationManager.ConnectionStrings["PostgresDb"]?.ConnectionString
                ?? throw new InvalidOperationException("Connection string 'PostgresDb' was not found in App.config.");
        }

        private NpgsqlConnection CreateConnection() => new NpgsqlConnection(_connectionString);

        #region Schema Inspection Helpers

        private async Task EnsureSchemaLoadedAsync(NpgsqlConnection conn)
        {
            if (_schemaColumns != null) return;

            var cols = new HashSet<(string Table, string Column)>();
            try
            {
                const string sql = @"
                    SELECT LOWER(table_name), LOWER(column_name)
                    FROM information_schema.columns
                    WHERE table_schema = 'public';";

                await using var cmd = new NpgsqlCommand(sql, conn);
                await using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    cols.Add((reader.GetString(0), reader.GetString(1)));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Schema Inspection Warning]: {ex.Message}");
            }

            _schemaColumns = cols;
        }

        private async Task EnsureTrainingSchemaAsync(NpgsqlConnection conn)
        {
            if (_trainingSchemaEnsured) return;

            try
            {
                const string sql = @"
                    ALTER TABLE public.qualification_catalog
                        ADD COLUMN IF NOT EXISTS duration_days INT NOT NULL DEFAULT 2,
                        ADD COLUMN IF NOT EXISTS description TEXT;

                    ALTER TABLE public.user_qualifications
                        ADD COLUMN IF NOT EXISTS training_status VARCHAR(50) DEFAULT 'Not scheduled',
                        ADD COLUMN IF NOT EXISTS training_date DATE;

                    CREATE TABLE IF NOT EXISTS public.training_requests (
                        id SERIAL PRIMARY KEY,
                        user_id INT NOT NULL REFERENCES public.users(id) ON DELETE CASCADE,
                        qualification_id INT NOT NULL REFERENCES public.qualification_catalog(id) ON DELETE CASCADE,
                        preferred_start_date DATE NOT NULL,
                        duration_days INT NOT NULL DEFAULT 2,
                        affected_shifts_count INT NOT NULL DEFAULT 0,
                        status VARCHAR(30) NOT NULL DEFAULT 'PENDING',
                        reviewer_note TEXT,
                        submitted_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
                        reviewed_at TIMESTAMP
                    );";

                await using var cmd = new NpgsqlCommand(sql, conn);
                await cmd.ExecuteNonQueryAsync();
                _trainingSchemaEnsured = true;
                _schemaColumns = null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[EnsureTrainingSchema Warning]: {ex.Message}");
            }
        }

        private bool HasColumn(string table, string column) =>
            _schemaColumns != null && _schemaColumns.Contains((table.ToLowerInvariant(), column.ToLowerInvariant()));

        private bool HasTable(string table) =>
            _schemaColumns != null && _schemaColumns.Any(x => x.Table == table.ToLowerInvariant());

        private string GetUserNameExpr()
        {
            var candidates = new List<string>();
            if (HasColumn("users", "full_name")) candidates.Add("u.full_name");
            if (HasColumn("users", "name")) candidates.Add("u.name");
            if (HasColumn("users", "username")) candidates.Add("u.username");
            candidates.Add("'Mechanic #' || u.id::text");
            return $"COALESCE({string.Join(", ", candidates)})";
        }

        private string GetQualTitleExpr()
        {
            var candidates = new List<string>();
            if (HasColumn("qualification_catalog", "name")) candidates.Add("qc.name");
            if (HasColumn("qualification_catalog", "title")) candidates.Add("qc.title");
            if (HasColumn("qualification_catalog", "code")) candidates.Add("qc.code");
            candidates.Add("'Qualification #' || uq.qualification_id::text");
            return $"COALESCE({string.Join(", ", candidates)})";
        }

        private string GetSubnoteExpr(string titleExpr)
        {
            if (HasColumn("user_qualifications", "notes"))
                return "COALESCE(NULLIF(uq.notes, ''), 'All authorizations lapse')";
            if (HasColumn("user_qualifications", "remarks"))
                return "COALESCE(NULLIF(uq.remarks, ''), 'All authorizations lapse')";
            if (HasColumn("qualification_catalog", "description"))
                return "COALESCE(NULLIF(qc.description, ''), 'All authorizations lapse')";

            return $"CASE WHEN {titleExpr} ILIKE '%licence%' OR {titleExpr} ILIKE '%license%' OR {titleExpr} ILIKE '%caap%' " +
                   "THEN 'All authorizations suspended (as entered, not verified)' " +
                   "ELSE 'All authorizations lapse' END";
        }

        #endregion

        #region Training Catalog Rules (Read-Only Reference)

        public async Task<List<TrainingCatalogRuleItem>> GetTrainingCatalogRulesAsync()
        {
            var items = new List<TrainingCatalogRuleItem>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await EnsureSchemaLoadedAsync(conn);

            bool hasRoleReq = HasTable("role_requirements")
                              && HasColumn("role_requirements", "role_code")
                              && HasColumn("role_requirements", "qualification_id");

            string rolesExpr = hasRoleReq
                ? @"COALESCE((
                        SELECT STRING_AGG(DISTINCT UPPER(rr.role_code), ', ' ORDER BY UPPER(rr.role_code))
                        FROM public.role_requirements rr
                        WHERE rr.qualification_id = qc.id
                          AND COALESCE(rr.is_required, true) = true
                    ), 'All Roles')"
                : "'All Roles'";

            string sql = $@"
                SELECT 
                    qc.id,
                    COALESCE(qc.code, 'CERT-' || qc.id::text) AS code,
                    COALESCE(qc.name, qc.code, 'Qualification #' || qc.id::text) AS name,
                    COALESCE(qc.expiration_days, 730) AS expiration_days,
                    COALESCE(qc.duration_days, 2) AS duration_days,
                    COALESCE(qc.description, '') AS description,
                    {rolesExpr} AS required_roles
                FROM public.qualification_catalog qc
                ORDER BY qc.id ASC;";

            await using var cmd = new NpgsqlCommand(sql, conn);
            await using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                string rolesRaw = reader.IsDBNull(6) ? "All Roles" : reader.GetString(6);
                var roleList = rolesRaw
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(r => !r.Equals("All Roles", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                items.Add(new TrainingCatalogRuleItem
                {
                    Id = reader.GetInt32(0),
                    Code = reader.GetString(1),
                    Name = reader.GetString(2),
                    ExpirationDays = Math.Max(0, Convert.ToInt32(reader.GetValue(3))),
                    DurationDays = Math.Max(1, Convert.ToInt32(reader.GetValue(4))),
                    Description = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                    RequiredRoles = rolesRaw,
                    RoleCodes = roleList
                });
            }

            return items;
        }

        #endregion

        #region Auth & User Settings

        public async Task<(bool Success, UserProfile? User, string ErrorMessage)> AuthenticateUserAsync(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                return (false, null, "Please enter both username and password.");
            }

            const string query = @"
                SELECT id, username, password_hash, full_name, position, role, avatar_url, COALESCE(is_active, true)
                FROM users
                WHERE LOWER(username) = LOWER(@username);";

            try
            {
                await using var conn = CreateConnection();
                await conn.OpenAsync();

                await using var cmd = new NpgsqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@username", username.Trim());

                await using var reader = await cmd.ExecuteReaderAsync();

                if (!await reader.ReadAsync())
                {
                    return (false, null, "Invalid username or password.");
                }

                bool isActive = reader.GetBoolean(7);
                if (!isActive)
                {
                    return (false, null, "Account has been deactivated.");
                }

                string storedPassword = reader.GetString(2);

                if (password != storedPassword)
                {
                    return (false, null, "Invalid username or password.");
                }

                var user = new UserProfile
                {
                    Id = reader.GetInt32(0),
                    Username = reader.GetString(1),
                    Password = storedPassword,
                    Name = reader.GetString(3),
                    Position = reader.IsDBNull(4) ? "Manager" : reader.GetString(4),
                    Role = reader.IsDBNull(5) ? "Admin" : reader.GetString(5),
                    AvatarUrl = reader.IsDBNull(6) ? null : reader.GetString(6)
                };

                return (true, user, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, null, $"Database Connection Error: {ex.Message}");
            }
        }

        public async Task<bool> UpdatePasswordAsync(int userId, string newPassword)
        {
            const string query = "UPDATE users SET password_hash = @password WHERE id = @userId;";

            try
            {
                await using var conn = CreateConnection();
                await conn.OpenAsync();

                await using var cmd = new NpgsqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@password", newPassword);
                cmd.Parameters.AddWithValue("@userId", userId);

                return await cmd.ExecuteNonQueryAsync() > 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[UpdatePassword Error]: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> UpdateUsernameAsync(int userId, string newUsername)
        {
            const string query = "UPDATE users SET username = @username WHERE id = @userId;";

            try
            {
                await using var conn = CreateConnection();
                await conn.OpenAsync();

                await using var cmd = new NpgsqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@username", newUsername.Trim());
                cmd.Parameters.AddWithValue("@userId", userId);

                return await cmd.ExecuteNonQueryAsync() > 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[UpdateUsername Error]: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> UpdateProfilePictureAsync(int userId, string avatarUrlOrBase64)
        {
            const string query = "UPDATE users SET avatar_url = @avatarUrl WHERE id = @userId;";

            try
            {
                await using var conn = CreateConnection();
                await conn.OpenAsync();

                await using var cmd = new NpgsqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@avatarUrl", avatarUrlOrBase64);
                cmd.Parameters.AddWithValue("@userId", userId);

                return await cmd.ExecuteNonQueryAsync() > 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[UpdateProfilePicture Error]: {ex.Message}");
                return false;
            }
        }

        #endregion

        #region Roster Planning

        public async Task<Dictionary<int, List<ExpiredCertDetail>>> GetQualificationAlertCertsAsync()
        {
            var alertCertsMap = new Dictionary<int, List<ExpiredCertDetail>>();

            const string query = @"
                SELECT 
                    uq.user_id,
                    COALESCE(qc.code, qc.name, 'L2_LINE_MAINT') AS cert_id,
                    uq.completion_date AS issued_date,
                    uq.expiration_date AS expiry_date
                FROM public.user_qualifications uq
                LEFT JOIN public.qualification_catalog qc ON qc.id = uq.qualification_id
                WHERE uq.status ILIKE 'EXPIRED' 
                   OR uq.status ILIKE 'EXPIRING%'
                   OR uq.expiration_date <= (CURRENT_DATE + INTERVAL '30 days')
                ORDER BY uq.expiration_date ASC;";

            await using var conn = CreateConnection();
            await conn.OpenAsync();

            await using var cmd = new NpgsqlCommand(query, conn);
            await using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                int uid = reader.GetInt32(0);
                var detail = new ExpiredCertDetail
                {
                    CertId = reader.GetString(1),
                    IssuedDate = reader.IsDBNull(2) ? null : reader.GetDateTime(2),
                    ExpiryDate = reader.IsDBNull(3) ? null : reader.GetDateTime(3)
                };

                if (!alertCertsMap.ContainsKey(uid))
                {
                    alertCertsMap[uid] = new List<ExpiredCertDetail>();
                }
                alertCertsMap[uid].Add(detail);
            }

            return alertCertsMap;
        }

        public async Task<List<(MechanicRosterRow Row, string AmtLicense, string AffectedShift)>> GetRosterMechanicsAsync()
        {
            var results = new List<(MechanicRosterRow, string, string)>();

            const string query = @"
                SELECT 
                    v.user_id, 
                    v.full_name, 
                    v.primary_role,
                    v.overall_status,
                    v.is_core_expired,
                    COALESCE(u.amt_license, 'AMT-' || LPAD(v.user_id::text, 5, '0')) AS amt_license,
                    COALESCE(ra.shift_type || ' (' || TO_CHAR(ra.work_date, 'Dy') || ')', 'Off (Wed)') AS affected_shift
                FROM view_mechanic_qualification_summary v
                LEFT JOIN users u ON u.id = v.user_id
                LEFT JOIN LATERAL (
                    SELECT shift_type, work_date 
                    FROM roster_assignments 
                    WHERE user_id = v.user_id AND work_date >= CURRENT_DATE
                    ORDER BY work_date ASC
                    LIMIT 1
                ) ra ON true
                ORDER BY v.user_id ASC;";

            await using var conn = CreateConnection();
            await conn.OpenAsync();

            await using var cmd = new NpgsqlCommand(query, conn);
            await using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                int userId = reader.GetInt32(0);
                var row = new MechanicRosterRow
                {
                    UserId = userId,
                    FullName = reader.GetString(1),
                    PrimaryRole = reader.IsDBNull(2) ? "NCS" : reader.GetString(2),
                    QualificationStatus = reader.IsDBNull(3) ? "VALID" : reader.GetString(3),
                    IsCoreExpired = !reader.IsDBNull(4) && reader.GetBoolean(4)
                };

                string amtLicense = reader.IsDBNull(5) ? $"AMT-{userId:D5}" : reader.GetString(5);
                string affectedShift = reader.IsDBNull(6) ? "Off (Wed)" : reader.GetString(6);

                results.Add((row, amtLicense, affectedShift));
            }

            return results;
        }

        public async Task<Dictionary<(int userId, DateTime date), string>> GetWeeklyShiftsAsync(DateTime weekStart, DateTime weekEnd)
        {
            var shiftMap = new Dictionary<(int userId, DateTime date), string>();

            const string query = @"
                SELECT user_id, work_date, shift_type 
                FROM roster_assignments 
                WHERE work_date BETWEEN @startDate AND @endDate;";

            await using var conn = CreateConnection();
            await conn.OpenAsync();

            await using var cmd = new NpgsqlCommand(query, conn);
            cmd.Parameters.AddWithValue("startDate", weekStart);
            cmd.Parameters.AddWithValue("endDate", weekEnd);

            await using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                int uid = reader.GetInt32(0);
                DateTime date = reader.GetDateTime(1).Date;
                string shift = reader.GetString(2);
                shiftMap[(uid, date)] = shift;
            }

            return shiftMap;
        }

        public async Task PublishWeeklyRosterAsync(IEnumerable<MechanicRosterRow> mechanics, DateTime weekStart)
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var transaction = await conn.BeginTransactionAsync();

            const string upsertQuery = @"
                INSERT INTO roster_assignments (user_id, work_date, shift_type, updated_at)
                VALUES (@userId, @workDate, @shiftType, CURRENT_TIMESTAMP)
                ON CONFLICT (user_id, work_date) 
                DO UPDATE SET shift_type = EXCLUDED.shift_type, updated_at = CURRENT_TIMESTAMP;";

            foreach (var row in mechanics)
            {
                for (int i = 0; i < 7; i++)
                {
                    DateTime date = weekStart.AddDays(i).Date;
                    string shift = row.Days[i].SelectedShift;

                    await using var cmd = new NpgsqlCommand(upsertQuery, conn, transaction);
                    cmd.Parameters.AddWithValue("userId", row.UserId);
                    cmd.Parameters.AddWithValue("workDate", date);
                    cmd.Parameters.AddWithValue("shiftType", shift);

                    await cmd.ExecuteNonQueryAsync();
                }
            }

            await transaction.CommitAsync();
        }

        public async Task<(int AffectedShifts, string CourseCode)> BookRecertificationTrainingAsync(
            int userId,
            string? certCode,
            DateTime startDate,
            int durationDays = 2)
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await EnsureSchemaLoadedAsync(conn);
            await using var tx = await conn.BeginTransactionAsync();

            int targetQualId = 0;
            string resolvedCode = certCode ?? "RECERT";

            if (!string.IsNullOrWhiteSpace(certCode))
            {
                const string findByCodeSql = @"
                    SELECT uq.qualification_id, COALESCE(qc.code, @certCode)
                    FROM public.user_qualifications uq
                    JOIN public.qualification_catalog qc ON qc.id = uq.qualification_id
                    WHERE uq.user_id = @userId
                      AND (UPPER(qc.code) = UPPER(@certCode) OR UPPER(qc.name) = UPPER(@certCode))
                    LIMIT 1;";

                await using var codeCmd = new NpgsqlCommand(findByCodeSql, conn, tx);
                codeCmd.Parameters.AddWithValue("userId", userId);
                codeCmd.Parameters.AddWithValue("certCode", certCode.Trim());

                await using var rdr = await codeCmd.ExecuteReaderAsync();
                if (await rdr.ReadAsync())
                {
                    targetQualId = rdr.GetInt32(0);
                    resolvedCode = rdr.GetString(1);
                }
            }

            if (targetQualId <= 0)
            {
                const string fallbackQualSql = @"
                    SELECT uq.qualification_id, COALESCE(qc.code, 'RECERT')
                    FROM public.user_qualifications uq
                    LEFT JOIN public.qualification_catalog qc ON qc.id = uq.qualification_id
                    WHERE uq.user_id = @userId
                      AND uq.expiration_date IS NOT NULL
                    ORDER BY
                        CASE WHEN COALESCE(qc.name, '') ILIKE '%licence%' OR COALESCE(qc.name, '') ILIKE '%license%' THEN 1 ELSE 0 END ASC,
                        uq.expiration_date ASC
                    LIMIT 1;";

                await using var fbCmd = new NpgsqlCommand(fallbackQualSql, conn, tx);
                fbCmd.Parameters.AddWithValue("userId", userId);

                await using var rdr = await fbCmd.ExecuteReaderAsync();
                if (!await rdr.ReadAsync())
                {
                    throw new InvalidOperationException("No expiring or expired qualification record found for this mechanic.");
                }

                targetQualId = rdr.GetInt32(0);
                resolvedCode = rdr.GetString(1);
            }

            int affectedShifts = 0;
            DateTime endDate = startDate.Date.AddDays(Math.Max(1, durationDays) - 1);

            if (HasTable("roster_assignments"))
            {
                const string updateRosterSql = @"
                    UPDATE public.roster_assignments
                    SET shift_type = 'Training',
                        updated_at = CURRENT_TIMESTAMP
                    WHERE user_id = @userId
                      AND work_date BETWEEN @startDate AND @endDate
                      AND COALESCE(shift_type, 'Off') NOT IN ('Off', 'Training');";

                await using var rosterCmd = new NpgsqlCommand(updateRosterSql, conn, tx);
                rosterCmd.Parameters.AddWithValue("userId", userId);
                rosterCmd.Parameters.AddWithValue("startDate", startDate.Date);
                rosterCmd.Parameters.AddWithValue("endDate", endDate);
                affectedShifts = await rosterCmd.ExecuteNonQueryAsync();
            }

            const string updatePendingSql = @"
                UPDATE public.training_requests
                SET preferred_start_date = @startDate,
                    duration_days = @durationDays,
                    affected_shifts_count = @affectedShifts,
                    status = 'APPROVED',
                    reviewer_note = 'Booked directly from Roster Planning',
                    reviewed_at = CURRENT_TIMESTAMP
                WHERE id = (
                    SELECT id FROM public.training_requests
                    WHERE user_id = @userId
                      AND qualification_id = @qualId
                      AND UPPER(status) = 'PENDING'
                    ORDER BY submitted_at DESC
                    LIMIT 1
                );";

            int updatedRows;
            await using (var updCmd = new NpgsqlCommand(updatePendingSql, conn, tx))
            {
                updCmd.Parameters.AddWithValue("userId", userId);
                updCmd.Parameters.AddWithValue("qualId", targetQualId);
                updCmd.Parameters.AddWithValue("startDate", startDate.Date);
                updCmd.Parameters.AddWithValue("durationDays", durationDays);
                updCmd.Parameters.AddWithValue("affectedShifts", affectedShifts);
                updatedRows = await updCmd.ExecuteNonQueryAsync();
            }

            if (updatedRows == 0)
            {
                const string insertSql = @"
                    INSERT INTO public.training_requests (
                        user_id, qualification_id, preferred_start_date, duration_days,
                        affected_shifts_count, status, reviewer_note, submitted_at, reviewed_at
                    )
                    VALUES (
                        @userId, @qualId, @startDate, @durationDays,
                        @affectedShifts, 'APPROVED', 'Booked directly from Roster Planning',
                        CURRENT_TIMESTAMP, CURRENT_TIMESTAMP
                    );";

                await using var insCmd = new NpgsqlCommand(insertSql, conn, tx);
                insCmd.Parameters.AddWithValue("userId", userId);
                insCmd.Parameters.AddWithValue("qualId", targetQualId);
                insCmd.Parameters.AddWithValue("startDate", startDate.Date);
                insCmd.Parameters.AddWithValue("durationDays", durationDays);
                insCmd.Parameters.AddWithValue("affectedShifts", affectedShifts);
                await insCmd.ExecuteNonQueryAsync();
            }

            const string syncQualSql = @"
                UPDATE public.user_qualifications
                SET training_status = 'Scheduled',
                    training_date = @startDate
                WHERE user_id = @userId
                  AND qualification_id = @qualId;";

            await using (var qualCmd = new NpgsqlCommand(syncQualSql, conn, tx))
            {
                qualCmd.Parameters.AddWithValue("userId", userId);
                qualCmd.Parameters.AddWithValue("qualId", targetQualId);
                qualCmd.Parameters.AddWithValue("startDate", startDate.Date);
                await qualCmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            return (affectedShifts, resolvedCode);
        }

        public async Task<HashSet<int>> GetQualifiedNcsReplacementUserIdsAsync(string targetRole, DateTime shiftDate)
        {
            var qualifiedIds = new HashSet<int>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureSchemaLoadedAsync(conn);

            bool hasRoleReqTable = HasTable("role_requirements")
                                   && HasColumn("role_requirements", "role_code")
                                   && HasColumn("role_requirements", "qualification_id");

            string reqCheckClause = hasRoleReqTable
                ? @"AND NOT EXISTS (
                        SELECT 1
                        FROM public.role_requirements rr
                        WHERE UPPER(rr.role_code) = UPPER(@targetRole)
                          AND COALESCE(rr.is_required, true) = true
                          AND NOT EXISTS (
                              SELECT 1
                              FROM public.user_qualifications uq
                              WHERE uq.user_id = u.id
                                AND uq.qualification_id = rr.qualification_id
                                AND uq.expiration_date IS NOT NULL
                                AND uq.expiration_date > @shiftDate
                          )
                    )"
                : string.Empty;

            string sql = $@"
                SELECT u.id
                FROM public.users u
                LEFT JOIN view_mechanic_qualification_summary v ON v.user_id = u.id
                WHERE UPPER(COALESCE(u.primary_role, v.primary_role, '')) = 'NCS'
                  AND COALESCE(u.is_active, true) = true
                  AND COALESCE(v.is_core_expired, false) = false
                  AND UPPER(COALESCE(v.overall_status, 'VALID')) IN ('VALID', 'EXPIRING_SOON')
                  {reqCheckClause};";

            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("targetRole", targetRole.Trim());
            cmd.Parameters.AddWithValue("shiftDate", shiftDate.Date);

            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                qualifiedIds.Add(reader.GetInt32(0));
            }

            return qualifiedIds;
        }

        #endregion

        #region Request Training (Mechanic & Manager Approvals)

        public async Task<List<TrainingCourseOptionItem>> GetMechanicTrainingCourseOptionsAsync(int userId)
        {
            var options = new List<TrainingCourseOptionItem>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await EnsureSchemaLoadedAsync(conn);

            string durationExpr = HasColumn("qualification_catalog", "duration_days")
                ? "COALESCE(qc.duration_days, 2)"
                : "2";

            string query = $@"
                SELECT 
                    qc.id,
                    qc.code,
                    qc.name,
                    {durationExpr} AS duration_days,
                    uq.expiration_date
                FROM public.user_qualifications uq
                JOIN public.qualification_catalog qc ON qc.id = uq.qualification_id
                WHERE uq.user_id = @userId
                  AND uq.expiration_date IS NOT NULL
                  AND (uq.expiration_date - CURRENT_DATE) <= 90
                  AND qc.name NOT ILIKE '%licence%'
                  AND qc.name NOT ILIKE '%license%'
                  AND qc.name NOT ILIKE '%caap%'
                  AND NOT EXISTS (
                      SELECT 1
                      FROM public.training_requests tr
                      WHERE tr.user_id = @userId
                        AND tr.qualification_id = qc.id
                        AND UPPER(tr.status) IN ('PENDING', 'APPROVED')
                  )
                ORDER BY uq.expiration_date ASC, qc.id ASC;";

            await using var cmd = new NpgsqlCommand(query, conn);
            cmd.Parameters.AddWithValue("userId", userId);

            await using var reader = await cmd.ExecuteReaderAsync();
            DateTime today = DateTime.Today;

            while (await reader.ReadAsync())
            {
                DateTime expiry = reader.GetDateTime(4).Date;
                int daysLeft = (expiry - today).Days;

                options.Add(new TrainingCourseOptionItem
                {
                    QualificationId = reader.GetInt32(0),
                    Code = reader.GetString(1),
                    Name = reader.GetString(2),
                    DurationDays = Convert.ToInt32(reader.GetValue(3)),
                    ExpiryDate = expiry,
                    DaysLeft = daysLeft
                });
            }

            return options;
        }

        public async Task<int> CountMechanicWorkingShiftsInRangeAsync(int userId, DateTime startDate, DateTime endDate)
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureSchemaLoadedAsync(conn);

            if (!HasTable("roster_assignments")) return 0;

            const string sql = @"
                SELECT COUNT(*)
                FROM public.roster_assignments
                WHERE user_id = @userId
                  AND work_date BETWEEN @startDate AND @endDate
                  AND COALESCE(shift_type, 'Off') NOT IN ('Off', 'Training');";

            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("userId", userId);
            cmd.Parameters.AddWithValue("startDate", startDate.Date);
            cmd.Parameters.AddWithValue("endDate", endDate.Date);

            return Convert.ToInt32(await cmd.ExecuteScalarAsync() ?? 0);
        }

        public async Task SubmitTrainingRequestAsync(
            int userId,
            int qualificationId,
            DateTime preferredStartDate,
            int durationDays,
            int affectedShiftsCount)
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await using var tx = await conn.BeginTransactionAsync();

            const string checkDupSql = @"
                SELECT COUNT(*)
                FROM public.training_requests
                WHERE user_id = @userId
                  AND qualification_id = @qualId
                  AND status ILIKE 'PENDING';";

            await using (var checkCmd = new NpgsqlCommand(checkDupSql, conn, tx))
            {
                checkCmd.Parameters.AddWithValue("userId", userId);
                checkCmd.Parameters.AddWithValue("qualId", qualificationId);
                long existingPending = Convert.ToInt64(await checkCmd.ExecuteScalarAsync() ?? 0L);
                if (existingPending > 0)
                {
                    throw new InvalidOperationException("You already have a pending training request for this certificate.");
                }
            }

            const string insertReqSql = @"
                INSERT INTO public.training_requests (
                    user_id, qualification_id, preferred_start_date, duration_days, affected_shifts_count, status, submitted_at
                )
                VALUES (
                    @userId, @qualId, @startDate, @durationDays, @affectedShifts, 'PENDING', CURRENT_TIMESTAMP
                );";

            await using (var cmd1 = new NpgsqlCommand(insertReqSql, conn, tx))
            {
                cmd1.Parameters.AddWithValue("userId", userId);
                cmd1.Parameters.AddWithValue("qualId", qualificationId);
                cmd1.Parameters.AddWithValue("startDate", preferredStartDate.Date);
                cmd1.Parameters.AddWithValue("durationDays", durationDays);
                cmd1.Parameters.AddWithValue("affectedShifts", affectedShiftsCount);
                await cmd1.ExecuteNonQueryAsync();
            }

            const string updateQualSql = @"
                UPDATE public.user_qualifications
                SET training_status = 'Requested',
                    training_date = @startDate
                WHERE user_id = @userId
                  AND qualification_id = @qualId;";

            await using (var cmd2 = new NpgsqlCommand(updateQualSql, conn, tx))
            {
                cmd2.Parameters.AddWithValue("userId", userId);
                cmd2.Parameters.AddWithValue("qualId", qualificationId);
                cmd2.Parameters.AddWithValue("startDate", preferredStartDate.Date);
                await cmd2.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
        }

        public async Task CancelPendingTrainingRequestAsync(int requestId, int userId, int qualificationId)
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await using var tx = await conn.BeginTransactionAsync();

            const string deleteSql = @"
                DELETE FROM public.training_requests
                WHERE id = @reqId
                  AND user_id = @userId
                  AND status ILIKE 'PENDING';";

            int deleted;
            await using (var cmd1 = new NpgsqlCommand(deleteSql, conn, tx))
            {
                cmd1.Parameters.AddWithValue("reqId", requestId);
                cmd1.Parameters.AddWithValue("userId", userId);
                deleted = await cmd1.ExecuteNonQueryAsync();
            }

            if (deleted > 0)
            {
                const string resetQualSql = @"
                    UPDATE public.user_qualifications
                    SET training_status = 'Not scheduled',
                        training_date = NULL
                    WHERE user_id = @userId
                      AND qualification_id = @qualId;";

                await using var cmd2 = new NpgsqlCommand(resetQualSql, conn, tx);
                cmd2.Parameters.AddWithValue("userId", userId);
                cmd2.Parameters.AddWithValue("qualId", qualificationId);
                await cmd2.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
        }

        public async Task<List<MechanicTrainingRequestRow>> GetMechanicTrainingRequestsAsync(int userId)
        {
            var list = new List<MechanicTrainingRequestRow>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);

            const string sql = @"
                SELECT 
                    tr.id,
                    tr.qualification_id,
                    qc.code,
                    qc.name,
                    tr.preferred_start_date,
                    tr.duration_days,
                    tr.affected_shifts_count,
                    tr.status,
                    tr.reviewer_note,
                    tr.submitted_at,
                    tr.reviewed_at
                FROM public.training_requests tr
                JOIN public.qualification_catalog qc ON qc.id = tr.qualification_id
                WHERE tr.user_id = @userId
                ORDER BY tr.submitted_at DESC;";

            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("userId", userId);

            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                list.Add(new MechanicTrainingRequestRow
                {
                    Id = reader.GetInt32(0),
                    QualificationId = reader.GetInt32(1),
                    Code = reader.GetString(2),
                    CourseName = reader.GetString(3),
                    PreferredStartDate = reader.GetDateTime(4).Date,
                    DurationDays = reader.GetInt32(5),
                    AffectedShiftsCount = reader.GetInt32(6),
                    Status = reader.GetString(7).ToUpperInvariant(),
                    ReviewerNote = reader.IsDBNull(8) ? null : reader.GetString(8),
                    SubmittedAt = reader.GetDateTime(9),
                    ReviewedAt = reader.IsDBNull(10) ? null : reader.GetDateTime(10)
                });
            }

            return list;
        }

        public async Task<List<PendingTrainingRequestItem>> GetPendingTrainingRequestsAsync()
        {
            var list = new List<PendingTrainingRequestItem>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await EnsureSchemaLoadedAsync(conn);

            string shiftImpactExpr = HasTable("roster_assignments")
                ? @"COALESCE((
                        SELECT COUNT(*)
                        FROM public.roster_assignments ra
                        WHERE ra.user_id = tr.user_id
                          AND ra.work_date BETWEEN tr.preferred_start_date AND (tr.preferred_start_date + (tr.duration_days - 1))
                          AND COALESCE(ra.shift_type, 'Off') NOT IN ('Off', 'Training')
                    ), tr.affected_shifts_count)"
                : "tr.affected_shifts_count";

            string sql = $@"
                SELECT 
                    tr.id,
                    tr.user_id,
                    u.full_name,
                    COALESCE(NULLIF(u.amt_license, ''), 'EM-' || LPAD(u.id::text, 4, '0')) AS emp_code,
                    COALESCE(u.primary_role, 'AMT') AS primary_role,
                    tr.qualification_id,
                    qc.code,
                    qc.name,
                    tr.duration_days,
                    tr.preferred_start_date,
                    tr.submitted_at,
                    uq.expiration_date,
                    {shiftImpactExpr} AS live_affected_shifts
                FROM public.training_requests tr
                JOIN public.users u ON u.id = tr.user_id
                JOIN public.qualification_catalog qc ON qc.id = tr.qualification_id
                LEFT JOIN public.user_qualifications uq
                       ON uq.user_id = tr.user_id AND uq.qualification_id = tr.qualification_id
                WHERE tr.status ILIKE 'PENDING'
                ORDER BY tr.submitted_at ASC;";

            await using var cmd = new NpgsqlCommand(sql, conn);
            await using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                list.Add(new PendingTrainingRequestItem
                {
                    RequestId = reader.GetInt32(0),
                    UserId = reader.GetInt32(1),
                    MechanicName = reader.GetString(2),
                    EmployeeCode = reader.GetString(3),
                    PrimaryRole = reader.GetString(4),
                    QualificationId = reader.GetInt32(5),
                    CourseCode = reader.GetString(6),
                    CourseName = reader.GetString(7),
                    DurationDays = reader.GetInt32(8),
                    PreferredStartDate = reader.GetDateTime(9).Date,
                    SubmittedAt = reader.GetDateTime(10),
                    CurrentExpiryDate = reader.IsDBNull(11) ? null : reader.GetDateTime(11).Date,
                    AffectedShiftsCount = Convert.ToInt32(reader.GetValue(12))
                });
            }

            return list;
        }

        public async Task ApproveTrainingRequestAsync(
            int requestId,
            int userId,
            int qualificationId,
            DateTime approvedStartDate,
            int durationDays)
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await EnsureSchemaLoadedAsync(conn);
            await using var tx = await conn.BeginTransactionAsync();

            int updatedRosterShifts = 0;

            if (HasTable("roster_assignments"))
            {
                DateTime endDate = approvedStartDate.Date.AddDays(Math.Max(1, durationDays) - 1);
                const string updateRosterSql = @"
                    UPDATE public.roster_assignments
                    SET shift_type = 'Training',
                        updated_at = CURRENT_TIMESTAMP
                    WHERE user_id = @userId
                      AND work_date BETWEEN @startDate AND @endDate
                      AND COALESCE(shift_type, 'Off') NOT IN ('Off', 'Training');";

                await using var cmd3 = new NpgsqlCommand(updateRosterSql, conn, tx);
                cmd3.Parameters.AddWithValue("userId", userId);
                cmd3.Parameters.AddWithValue("startDate", approvedStartDate.Date);
                cmd3.Parameters.AddWithValue("endDate", endDate);
                updatedRosterShifts = await cmd3.ExecuteNonQueryAsync();
            }

            const string approveSql = @"
                UPDATE public.training_requests
                SET status = 'APPROVED',
                    preferred_start_date = @startDate,
                    affected_shifts_count = @updatedShifts,
                    reviewer_note = NULL,
                    reviewed_at = CURRENT_TIMESTAMP
                WHERE id = @reqId;";

            await using (var cmd1 = new NpgsqlCommand(approveSql, conn, tx))
            {
                cmd1.Parameters.AddWithValue("reqId", requestId);
                cmd1.Parameters.AddWithValue("startDate", approvedStartDate.Date);
                cmd1.Parameters.AddWithValue("updatedShifts", updatedRosterShifts);
                await cmd1.ExecuteNonQueryAsync();
            }

            const string updateQualSql = @"
                UPDATE public.user_qualifications
                SET training_status = 'Scheduled',
                    training_date = @startDate
                WHERE user_id = @userId
                  AND qualification_id = @qualId;";

            await using (var cmd2 = new NpgsqlCommand(updateQualSql, conn, tx))
            {
                cmd2.Parameters.AddWithValue("userId", userId);
                cmd2.Parameters.AddWithValue("qualId", qualificationId);
                cmd2.Parameters.AddWithValue("startDate", approvedStartDate.Date);
                await cmd2.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
        }

        public async Task DeclineTrainingRequestAsync(
            int requestId,
            int userId,
            int qualificationId,
            string reason)
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await using var tx = await conn.BeginTransactionAsync();

            const string declineSql = @"
                UPDATE public.training_requests
                SET status = 'REJECTED',
                    reviewer_note = @reason,
                    reviewed_at = CURRENT_TIMESTAMP
                WHERE id = @reqId;";

            await using (var cmd1 = new NpgsqlCommand(declineSql, conn, tx))
            {
                cmd1.Parameters.AddWithValue("reqId", requestId);
                cmd1.Parameters.AddWithValue("reason", reason.Trim());
                await cmd1.ExecuteNonQueryAsync();
            }

            const string resetQualSql = @"
                UPDATE public.user_qualifications
                SET training_status = 'Not scheduled',
                    training_date = NULL
                WHERE user_id = @userId
                  AND qualification_id = @qualId;";

            await using (var cmd2 = new NpgsqlCommand(resetQualSql, conn, tx))
            {
                cmd2.Parameters.AddWithValue("userId", userId);
                cmd2.Parameters.AddWithValue("qualId", qualificationId);
                await cmd2.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
        }

        #endregion

        #region Forecast & Training

        public async Task<(DateTime? ShiftStartDate, long PendingApprovalsCount)> GetForecastHeaderDataAsync()
        {
            DateTime? shiftStartDate = null;
            long pendingCount = 0;

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await EnsureSchemaLoadedAsync(conn);

            if (HasTable("roster_assignments") && HasColumn("roster_assignments", "work_date"))
            {
                const string shiftDateSql = @"
                    SELECT MIN(work_date)
                    FROM public.roster_assignments
                    WHERE work_date >= (CURRENT_DATE - INTERVAL '14 days');";

                await using var shiftCmd = new NpgsqlCommand(shiftDateSql, conn);
                var dateObj = await shiftCmd.ExecuteScalarAsync();
                if (dateObj != null && dateObj != DBNull.Value)
                {
                    shiftStartDate = Convert.ToDateTime(dateObj);
                }
            }

            if (HasTable("certificate_submissions"))
            {
                await using var certSubCmd = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM public.certificate_submissions WHERE approval_status ILIKE 'PENDING%';", conn);
                pendingCount += Convert.ToInt64(await certSubCmd.ExecuteScalarAsync() ?? 0);
            }

            if (HasTable("training_requests"))
            {
                await using var reqCmd = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM public.training_requests WHERE status ILIKE 'PENDING%';", conn);
                pendingCount += Convert.ToInt64(await reqCmd.ExecuteScalarAsync() ?? 0);
            }

            return (shiftStartDate, pendingCount);
        }

        public async Task<List<ForecastKpiRawItem>> GetForecastKpiRawDataAsync()
        {
            var items = new List<ForecastKpiRawItem>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await EnsureSchemaLoadedAsync(conn);

            string titleExpr = GetQualTitleExpr();

            string query = $@"
                SELECT 
                    uq.user_id,
                    uq.expiration_date,
                    {titleExpr} AS qual_title,
                    CASE
                        WHEN UPPER(COALESCE(tr.status, '')) = 'APPROVED' THEN 'Scheduled'
                        WHEN UPPER(COALESCE(tr.status, '')) = 'PENDING' THEN 'Requested'
                        ELSE 'Not scheduled'
                    END AS status_text,
                    tr.preferred_start_date AS training_date
                FROM public.user_qualifications uq
                LEFT JOIN public.qualification_catalog qc ON qc.id = uq.qualification_id
                LEFT JOIN LATERAL (
                    SELECT status, preferred_start_date
                    FROM public.training_requests
                    WHERE user_id = uq.user_id
                      AND qualification_id = uq.qualification_id
                      AND UPPER(status) IN ('APPROVED', 'PENDING')
                    ORDER BY CASE WHEN UPPER(status) = 'APPROVED' THEN 0 ELSE 1 END, submitted_at DESC
                    LIMIT 1
                ) tr ON true
                WHERE uq.expiration_date IS NOT NULL;";

            await using var cmd = new NpgsqlCommand(query, conn);
            await using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                items.Add(new ForecastKpiRawItem(
                    UserId: reader.GetInt32(0),
                    ExpiryDate: reader.GetDateTime(1).Date,
                    Title: reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    Status: reader.IsDBNull(3) ? "Not scheduled" : reader.GetString(3),
                    TrainingDate: reader.IsDBNull(4) ? null : reader.GetDateTime(4)
                ));
            }

            return items;
        }

        public async Task<List<ForecastRawRecord>> GetForecastRawItemsAsync()
        {
            var records = new List<ForecastRawRecord>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await EnsureSchemaLoadedAsync(conn);

            string personExpr = GetUserNameExpr();
            string titleExpr = GetQualTitleExpr();
            string subnoteExpr = GetSubnoteExpr(titleExpr);
            string catalogDurationExpr = HasColumn("qualification_catalog", "duration_days")
                ? "qc.duration_days"
                : "2";

            string rosterImpactExpr = HasTable("roster_assignments")
                ? @"COALESCE((
                        SELECT COUNT(*) 
                        FROM public.roster_assignments ra 
                        WHERE ra.user_id = uq.user_id 
                          AND ra.work_date >= GREATEST(uq.expiration_date, CURRENT_DATE)
                          AND COALESCE(ra.shift_type, 'Off') <> 'Off'
                    ), 0)"
                : "0";

            string query = $@"
                SELECT 
                    u.id AS user_id,
                    uq.qualification_id,
                    {personExpr} AS person_name,
                    {titleExpr} AS cert_title,
                    {subnoteExpr} AS cert_subnote,
                    uq.expiration_date,
                    {rosterImpactExpr} AS shift_impact,
                    CASE
                        WHEN UPPER(COALESCE(tr.status, '')) = 'APPROVED' THEN 'Scheduled'
                        WHEN UPPER(COALESCE(tr.status, '')) = 'PENDING' THEN 'Requested'
                        ELSE 'Not scheduled'
                    END AS status_text,
                    tr.preferred_start_date AS training_date,
                    COALESCE(tr.duration_days, {catalogDurationExpr}, 2) AS duration_days
                FROM public.user_qualifications uq
                JOIN public.users u ON u.id = uq.user_id
                LEFT JOIN public.qualification_catalog qc ON qc.id = uq.qualification_id
                LEFT JOIN LATERAL (
                    SELECT status, preferred_start_date, duration_days
                    FROM public.training_requests
                    WHERE user_id = uq.user_id
                      AND qualification_id = uq.qualification_id
                      AND UPPER(status) IN ('APPROVED', 'PENDING')
                    ORDER BY CASE WHEN UPPER(status) = 'APPROVED' THEN 0 ELSE 1 END, submitted_at DESC
                    LIMIT 1
                ) tr ON true
                WHERE uq.expiration_date IS NOT NULL
                ORDER BY uq.expiration_date ASC, u.id ASC;";

            await using var cmd = new NpgsqlCommand(query, conn);
            await using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                records.Add(new ForecastRawRecord(
                    UserId: reader.GetInt32(0),
                    QualificationId: reader.GetInt32(1),
                    PersonName: reader.GetString(2),
                    CertTitle: reader.GetString(3),
                    CertSubnote: reader.GetString(4),
                    ExpiryDate: reader.GetDateTime(5).Date,
                    ShiftImpact: Convert.ToInt32(reader.GetValue(6)),
                    StatusText: reader.IsDBNull(7) ? "Not scheduled" : reader.GetString(7),
                    TrainingDate: reader.IsDBNull(8) ? null : reader.GetDateTime(8),
                    DurationDays: Math.Max(1, Convert.ToInt32(reader.GetValue(9)))
                ));
            }

            return records;
        }

        public async Task<int> ScheduleTrainingFromForecastAsync(
            int userId,
            int qualificationId,
            DateTime startDate,
            int durationDays = 2)
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await EnsureSchemaLoadedAsync(conn);
            await using var tx = await conn.BeginTransactionAsync();

            int safeDuration = Math.Max(1, durationDays);
            DateTime endDate = startDate.Date.AddDays(safeDuration - 1);
            int affectedShifts = 0;

            if (HasTable("roster_assignments"))
            {
                const string updateRosterSql = @"
                    UPDATE public.roster_assignments
                    SET shift_type = 'Training',
                        updated_at = CURRENT_TIMESTAMP
                    WHERE user_id = @userId
                      AND work_date BETWEEN @startDate AND @endDate
                      AND COALESCE(shift_type, 'Off') NOT IN ('Off', 'Training');";

                await using var rosterCmd = new NpgsqlCommand(updateRosterSql, conn, tx);
                rosterCmd.Parameters.AddWithValue("userId", userId);
                rosterCmd.Parameters.AddWithValue("startDate", startDate.Date);
                rosterCmd.Parameters.AddWithValue("endDate", endDate);
                affectedShifts = await rosterCmd.ExecuteNonQueryAsync();
            }

            const string updateExistingSql = @"
                UPDATE public.training_requests
                SET preferred_start_date = @startDate,
                    duration_days = @durationDays,
                    affected_shifts_count = @affectedShifts,
                    status = 'APPROVED',
                    reviewer_note = 'Scheduled from Forecast & Training',
                    reviewed_at = CURRENT_TIMESTAMP
                WHERE id = (
                    SELECT id FROM public.training_requests
                    WHERE user_id = @userId
                      AND qualification_id = @qualId
                      AND UPPER(status) IN ('PENDING', 'APPROVED')
                    ORDER BY CASE WHEN UPPER(status) = 'APPROVED' THEN 0 ELSE 1 END, submitted_at DESC
                    LIMIT 1
                );";

            int updatedRows;
            await using (var updCmd = new NpgsqlCommand(updateExistingSql, conn, tx))
            {
                updCmd.Parameters.AddWithValue("userId", userId);
                updCmd.Parameters.AddWithValue("qualId", qualificationId);
                updCmd.Parameters.AddWithValue("startDate", startDate.Date);
                updCmd.Parameters.AddWithValue("durationDays", safeDuration);
                updCmd.Parameters.AddWithValue("affectedShifts", affectedShifts);
                updatedRows = await updCmd.ExecuteNonQueryAsync();
            }

            if (updatedRows == 0)
            {
                const string insertSql = @"
                    INSERT INTO public.training_requests (
                        user_id, qualification_id, preferred_start_date, duration_days,
                        affected_shifts_count, status, reviewer_note, submitted_at, reviewed_at
                    )
                    VALUES (
                        @userId, @qualId, @startDate, @durationDays,
                        @affectedShifts, 'APPROVED', 'Scheduled from Forecast & Training',
                        CURRENT_TIMESTAMP, CURRENT_TIMESTAMP
                    );";

                await using var insCmd = new NpgsqlCommand(insertSql, conn, tx);
                insCmd.Parameters.AddWithValue("userId", userId);
                insCmd.Parameters.AddWithValue("qualId", qualificationId);
                insCmd.Parameters.AddWithValue("startDate", startDate.Date);
                insCmd.Parameters.AddWithValue("durationDays", safeDuration);
                insCmd.Parameters.AddWithValue("affectedShifts", affectedShifts);
                await insCmd.ExecuteNonQueryAsync();
            }

            const string syncQualSql = @"
                UPDATE public.user_qualifications
                SET training_status = 'Scheduled',
                    training_date = @startDate
                WHERE user_id = @userId
                  AND qualification_id = @qualId;";

            await using (var qualCmd = new NpgsqlCommand(syncQualSql, conn, tx))
            {
                qualCmd.Parameters.AddWithValue("userId", userId);
                qualCmd.Parameters.AddWithValue("qualId", qualificationId);
                qualCmd.Parameters.AddWithValue("startDate", startDate.Date);
                await qualCmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            return affectedShifts;
        }

        public async Task ClearForecastTrainingAsync(int userId, int qualificationId)
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await using var tx = await conn.BeginTransactionAsync();

            const string cancelReqSql = @"
                DELETE FROM public.training_requests
                WHERE user_id = @userId
                  AND qualification_id = @qualId
                  AND UPPER(status) IN ('PENDING', 'APPROVED');";

            await using (var reqCmd = new NpgsqlCommand(cancelReqSql, conn, tx))
            {
                reqCmd.Parameters.AddWithValue("userId", userId);
                reqCmd.Parameters.AddWithValue("qualId", qualificationId);
                await reqCmd.ExecuteNonQueryAsync();
            }

            const string resetQualSql = @"
                UPDATE public.user_qualifications
                SET training_status = 'Not scheduled',
                    training_date = NULL
                WHERE user_id = @userId
                  AND qualification_id = @qualId;";

            await using (var qualCmd = new NpgsqlCommand(resetQualSql, conn, tx))
            {
                qualCmd.Parameters.AddWithValue("userId", userId);
                qualCmd.Parameters.AddWithValue("qualId", qualificationId);
                await qualCmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
        }

        public async Task ScheduleQualificationTrainingAsync(int userId, int qualificationId, DateTime? trainingDate, string trainingStatus = "Scheduled")
        {
            if (trainingDate.HasValue && trainingStatus.Equals("Scheduled", StringComparison.OrdinalIgnoreCase))
            {
                await ScheduleTrainingFromForecastAsync(userId, qualificationId, trainingDate.Value, 2);
                return;
            }

            await ClearForecastTrainingAsync(userId, qualificationId);
        }

        #endregion

        #region Mechanic Schedule

        public async Task<Dictionary<DateTime, string>> GetMechanicWeeklyScheduleAsync(int userId, DateTime startDate, DateTime endDate)
        {
            var shiftsByDate = new Dictionary<DateTime, string>();

            const string query = @"
                SELECT work_date, shift_type
                FROM public.roster_assignments
                WHERE user_id = @userId
                  AND work_date BETWEEN @startDate AND @endDate
                ORDER BY work_date ASC;";

            await using var conn = CreateConnection();
            await conn.OpenAsync();

            await using var cmd = new NpgsqlCommand(query, conn);
            cmd.Parameters.AddWithValue("userId", userId);
            cmd.Parameters.AddWithValue("startDate", startDate.Date);
            cmd.Parameters.AddWithValue("endDate", endDate.Date);

            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                DateTime workDate = reader.GetDateTime(0).Date;
                string shiftType = reader.IsDBNull(1) ? "Off" : reader.GetString(1);
                shiftsByDate[workDate] = shiftType;
            }

            return shiftsByDate;
        }

        #endregion

        #region Certificate Management

        public async Task<string> GetMechanicIdentityTagAsync(int userId)
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync();

            const string sql = @"
                SELECT 
                    COALESCE(NULLIF(amt_license, ''), 'EM-' || LPAD(id::text, 4, '0')),
                    COALESCE(primary_role, 'AMT')
                FROM public.users
                WHERE id = @userId;";

            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("userId", userId);
            await using var reader = await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                return $"{reader.GetString(0)} • {reader.GetString(1)}";
            }

            return $"EM-{userId:D4} • AMT";
        }

        public async Task<List<QualificationCatalogItem>> GetQualificationCatalogAsync()
        {
            var list = new List<QualificationCatalogItem>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();

            const string query = @"
                SELECT id, code, name, expiration_days
                FROM public.qualification_catalog
                ORDER BY id ASC;";

            await using var cmd = new NpgsqlCommand(query, conn);
            await using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                list.Add(new QualificationCatalogItem
                {
                    Id = reader.GetInt32(0),
                    Code = reader.GetString(1),
                    Name = reader.GetString(2),
                    ExpirationDays = reader.GetInt32(3)
                });
            }

            return list;
        }

        public async Task<List<MechanicCertificateRow>> GetMechanicCertificatesAsync(int userId)
        {
            var rows = new List<MechanicCertificateRow>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();

            const string query = @"
                SELECT 
                    uq.qualification_id,
                    qc.code,
                    qc.name,
                    uq.completion_date,
                    uq.expiration_date,
                    EXISTS (
                        SELECT 1 FROM public.certificate_submissions cs
                        WHERE cs.user_id = uq.user_id
                          AND cs.qualification_id = uq.qualification_id
                          AND cs.approval_status ILIKE 'PENDING'
                    ) AS has_pending
                FROM public.user_qualifications uq
                JOIN public.qualification_catalog qc ON qc.id = uq.qualification_id
                WHERE uq.user_id = @userId
                ORDER BY uq.expiration_date ASC;";

            await using var cmd = new NpgsqlCommand(query, conn);
            cmd.Parameters.AddWithValue("userId", userId);

            await using var reader = await cmd.ExecuteReaderAsync();
            DateTime today = DateTime.Today;

            while (await reader.ReadAsync())
            {
                DateTime issued = reader.GetDateTime(3).Date;
                DateTime expiry = reader.GetDateTime(4).Date;
                bool hasPending = reader.GetBoolean(5);

                int daysLeft = (expiry - today).Days;
                string pillText;
                string category;

                if (daysLeft < 0)
                {
                    pillText = $"EXPIRED • {Math.Abs(daysLeft)}D";
                    category = "Expired";
                }
                else if (daysLeft <= 30)
                {
                    pillText = $"EXPIRING • {daysLeft}D";
                    category = "Expiring";
                }
                else
                {
                    pillText = $"VALID • {daysLeft}D";
                    category = "Valid";
                }

                rows.Add(new MechanicCertificateRow
                {
                    QualificationId = reader.GetInt32(0),
                    Code = reader.GetString(1),
                    CourseName = reader.GetString(2),
                    IssuedDate = issued,
                    ExpiryDate = expiry,
                    StatusPillText = pillText,
                    StatusCategory = category,
                    HasPendingApproval = hasPending
                });
            }

            return rows;
        }

        public async Task<List<MechanicSubmissionRow>> GetMechanicSubmissionsAsync(int userId)
        {
            var submissions = new List<MechanicSubmissionRow>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();

            const string query = @"
                SELECT 
                    cs.id,
                    qc.code,
                    qc.name,
                    cs.submitted_at,
                    cs.approval_status,
                    cs.reviewer_note
                FROM public.certificate_submissions cs
                JOIN public.qualification_catalog qc ON qc.id = cs.qualification_id
                WHERE cs.user_id = @userId
                ORDER BY cs.submitted_at DESC;";

            await using var cmd = new NpgsqlCommand(query, conn);
            cmd.Parameters.AddWithValue("userId", userId);

            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                submissions.Add(new MechanicSubmissionRow
                {
                    Id = reader.GetInt32(0),
                    SubmissionType = "Certificate upload",
                    Code = reader.GetString(1),
                    CourseName = reader.GetString(2),
                    SubmittedAt = reader.GetDateTime(3),
                    ApprovalStatus = reader.GetString(4).ToUpperInvariant(),
                    ReviewerNote = reader.IsDBNull(5) ? null : reader.GetString(5)
                });
            }

            return submissions;
        }

        public async Task<int> GetNextExpectedSerialNumberAsync(int qualificationId, string courseCode)
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync();

            const string sql = @"
                SELECT COALESCE(MAX(serial_num), 0)
                FROM (
                    SELECT NULLIF(regexp_replace(extracted_serial, '\D', '', 'g'), '')::bigint AS serial_num
                    FROM public.certificate_submissions
                    WHERE (qualification_id = @qualId
                           OR REPLACE(LOWER(COALESCE(extracted_cert_id, '')), '-', '_') = REPLACE(LOWER(@courseCode), '-', '_'))
                      AND approval_status <> 'RETURNED'
                      AND extracted_serial IS NOT NULL
                    UNION ALL
                    SELECT NULLIF(regexp_replace(certificate_no, '\D', '', 'g'), '')::bigint AS serial_num
                    FROM public.qualifications
                    WHERE REPLACE(LOWER(course_code), '-', '_') = REPLACE(LOWER(@courseCode), '-', '_')
                      AND certificate_no IS NOT NULL
                ) s;";

            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("qualId", qualificationId);
            cmd.Parameters.AddWithValue("courseCode", courseCode);

            long maxExisting = Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L);
            return (int)(maxExisting + 1);
        }

        public async Task SubmitCertificateForApprovalAsync(
            int userId,
            int qualificationId,
            string fileName,
            string fileBase64,
            CertificateVerificationResult verification)
        {
            string normalizedCertId = string.IsNullOrWhiteSpace(verification.ExtractedCertId) ||
                                      verification.ExtractedCertId == "—" ||
                                      verification.ExtractedCertId.Equals("Not found", StringComparison.OrdinalIgnoreCase)
                ? verification.ExtractedCertId
                : verification.ExtractedCertId.Replace('-', '_').ToUpperInvariant();

            const string insertSql = @"
                INSERT INTO public.certificate_submissions (
                    user_id, qualification_id, file_name, file_base64,
                    extracted_name, extracted_cert_id, extracted_serial,
                    extracted_completion_date, calculated_valid_until,
                    check_name_status, check_cert_id_status, check_serial_status,
                    check_completion_status, check_valid_until_status,
                    verification_badge, verification_summary, approval_status, submitted_at
                )
                VALUES (
                    @userId, @qualId, @fileName, @fileBase64,
                    @extName, @extCertId, @extSerial,
                    @extCompDate, @calcValidUntil,
                    @chkName, @chkCertId, @chkSerial,
                    @chkComp, @chkValidUntil,
                    @badge, @summary, 'PENDING', CURRENT_TIMESTAMP
                );";

            await using var conn = CreateConnection();
            await conn.OpenAsync();

            await using var cmd = new NpgsqlCommand(insertSql, conn);
            cmd.Parameters.AddWithValue("userId", userId);
            cmd.Parameters.AddWithValue("qualId", qualificationId);
            cmd.Parameters.AddWithValue("fileName", fileName);
            cmd.Parameters.AddWithValue("fileBase64", fileBase64);
            cmd.Parameters.AddWithValue("extName", verification.ExtractedName);
            cmd.Parameters.AddWithValue("extCertId", normalizedCertId);
            cmd.Parameters.AddWithValue("extSerial", verification.ExtractedSerial);
            cmd.Parameters.AddWithValue("extCompDate", (object?)verification.ExtractedCompletionDate ?? DBNull.Value);
            cmd.Parameters.AddWithValue("calcValidUntil", (object?)verification.CalculatedValidUntil ?? DBNull.Value);
            cmd.Parameters.AddWithValue("chkName", verification.CheckNameStatus);
            cmd.Parameters.AddWithValue("chkCertId", verification.CheckCertIdStatus);
            cmd.Parameters.AddWithValue("chkSerial", verification.CheckSerialStatus);
            cmd.Parameters.AddWithValue("chkComp", verification.CheckCompletionStatus);
            cmd.Parameters.AddWithValue("chkValidUntil", verification.CheckValidUntilStatus);
            cmd.Parameters.AddWithValue("badge", verification.VerificationBadge);
            cmd.Parameters.AddWithValue("summary", verification.VerificationSummary);

            await cmd.ExecuteNonQueryAsync();
        }

        public async Task<List<PendingCertificateItem>> GetPendingCertificateSubmissionsAsync()
        {
            var list = new List<PendingCertificateItem>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();

            const string query = @"
                SELECT 
                    cs.id,
                    cs.user_id,
                    u.full_name,
                    COALESCE(NULLIF(u.amt_license, ''), 'EM-' || LPAD(u.id::text, 4, '0')) AS emp_code,
                    cs.qualification_id,
                    qc.code,
                    qc.name,
                    qc.expiration_days,
                    cs.file_name,
                    cs.file_base64,
                    cs.submitted_at,
                    COALESCE(cs.extracted_name, '—'),
                    CASE
                        WHEN cs.extracted_cert_id IS NULL OR cs.extracted_cert_id IN ('—', 'Not found')
                            THEN COALESCE(cs.extracted_cert_id, '—')
                        ELSE REPLACE(UPPER(cs.extracted_cert_id), '-', '_')
                    END,
                    COALESCE(cs.extracted_serial, '—'),
                    cs.extracted_completion_date,
                    cs.calculated_valid_until,
                    cs.check_name_status,
                    cs.check_cert_id_status,
                    cs.check_serial_status,
                    cs.check_completion_status,
                    cs.check_valid_until_status,
                    cs.verification_badge,
                    COALESCE(cs.verification_summary, ''),
                    uq.expiration_date AS prev_expiry,
                    COALESCE((
                        SELECT COUNT(*)
                        FROM public.roster_assignments ra
                        WHERE ra.user_id = cs.user_id
                          AND ra.work_date >= COALESCE(uq.expiration_date, CURRENT_DATE)
                          AND COALESCE(uq.expiration_date, CURRENT_DATE) <= CURRENT_DATE
                          AND ra.shift_type <> 'Off'
                    ), 0) AS flagged_shifts
                FROM public.certificate_submissions cs
                JOIN public.users u ON u.id = cs.user_id
                JOIN public.qualification_catalog qc ON qc.id = cs.qualification_id
                LEFT JOIN public.user_qualifications uq 
                       ON uq.user_id = cs.user_id AND uq.qualification_id = cs.qualification_id
                WHERE cs.approval_status ILIKE 'PENDING'
                ORDER BY cs.submitted_at ASC;";

            await using var cmd = new NpgsqlCommand(query, conn);
            await using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                list.Add(new PendingCertificateItem
                {
                    SubmissionId = reader.GetInt32(0),
                    UserId = reader.GetInt32(1),
                    MechanicName = reader.GetString(2),
                    EmployeeCode = reader.GetString(3),
                    QualificationId = reader.GetInt32(4),
                    CourseCode = reader.GetString(5),
                    CourseName = reader.GetString(6),
                    ExpirationDays = reader.GetInt32(7),
                    FileName = reader.GetString(8),
                    FileBase64 = reader.GetString(9),
                    SubmittedAt = reader.GetDateTime(10),
                    ExtractedName = reader.GetString(11),
                    ExtractedCertId = reader.GetString(12),
                    ExtractedSerial = reader.GetString(13),
                    ExtractedCompletionDate = reader.IsDBNull(14) ? null : reader.GetDateTime(14).Date,
                    CalculatedValidUntil = reader.IsDBNull(15) ? null : reader.GetDateTime(15).Date,
                    CheckNameStatus = reader.GetString(16),
                    CheckCertIdStatus = reader.GetString(17),
                    CheckSerialStatus = reader.GetString(18),
                    CheckCompletionStatus = reader.GetString(19),
                    CheckValidUntilStatus = reader.GetString(20),
                    VerificationBadge = reader.GetString(21),
                    VerificationSummary = reader.GetString(22),
                    PreviousExpiryDate = reader.IsDBNull(23) ? null : reader.GetDateTime(23).Date,
                    FlaggedShiftsCount = Convert.ToInt32(reader.GetValue(24))
                });
            }

            return list;
        }

        public async Task ApproveCertificateSubmissionAsync(PendingCertificateItem item)
        {
            DateTime completionDate = item.ExtractedCompletionDate ?? item.SubmittedAt.Date;
            DateTime validUntil = item.CalculatedValidUntil ?? completionDate.AddDays(item.ExpirationDays > 0 ? item.ExpirationDays : 730);

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureTrainingSchemaAsync(conn);
            await using var tx = await conn.BeginTransactionAsync();

            const string approveSql = @"
                UPDATE public.certificate_submissions
                SET approval_status = 'APPROVED',
                    reviewer_note = NULL,
                    reviewed_at = CURRENT_TIMESTAMP
                WHERE id = @subId;";

            await using (var cmd1 = new NpgsqlCommand(approveSql, conn, tx))
            {
                cmd1.Parameters.AddWithValue("subId", item.SubmissionId);
                await cmd1.ExecuteNonQueryAsync();
            }

            const string upsertQualSql = @"
                INSERT INTO public.user_qualifications (user_id, qualification_id, completion_date, expiration_date, training_status, training_date)
                VALUES (@userId, @qualId, @compDate, @expDate, 'Not scheduled', NULL)
                ON CONFLICT (user_id, qualification_id)
                DO UPDATE SET
                    completion_date = EXCLUDED.completion_date,
                    expiration_date = EXCLUDED.expiration_date,
                    training_status = 'Not scheduled',
                    training_date = NULL;";

            await using (var cmd2 = new NpgsqlCommand(upsertQualSql, conn, tx))
            {
                cmd2.Parameters.AddWithValue("userId", item.UserId);
                cmd2.Parameters.AddWithValue("qualId", item.QualificationId);
                cmd2.Parameters.AddWithValue("compDate", completionDate);
                cmd2.Parameters.AddWithValue("expDate", validUntil);
                await cmd2.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
        }

        public async Task ReturnCertificateSubmissionAsync(int submissionId, string reason)
        {
            const string returnSql = @"
                UPDATE public.certificate_submissions
                SET approval_status = 'RETURNED',
                    reviewer_note = @reason,
                    reviewed_at = CURRENT_TIMESTAMP
                WHERE id = @subId;";

            await using var conn = CreateConnection();
            await conn.OpenAsync();

            await using var cmd = new NpgsqlCommand(returnSql, conn);
            cmd.Parameters.AddWithValue("subId", submissionId);
            cmd.Parameters.AddWithValue("reason", reason.Trim());
            await cmd.ExecuteNonQueryAsync();
        }

        #endregion
    }
}