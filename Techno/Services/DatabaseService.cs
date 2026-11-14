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
        string PersonName,
        string CertTitle,
        string CertSubnote,
        DateTime ExpiryDate,
        int ShiftImpact,
        string StatusText,
        DateTime? TrainingDate);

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

        private string GetTrainingStatusExpr()
        {
            if (HasColumn("user_qualifications", "training_status"))
                return "COALESCE(NULLIF(uq.training_status, ''), uq.status, 'Not scheduled')";
            if (HasColumn("user_qualifications", "status"))
                return "COALESCE(NULLIF(uq.status, ''), 'Not scheduled')";
            return "'Not scheduled'";
        }

        private string GetTrainingDateExpr()
        {
            if (HasColumn("user_qualifications", "training_date"))
                return "uq.training_date";
            if (HasColumn("user_qualifications", "scheduled_date"))
                return "uq.scheduled_date";
            return "NULL::date";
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

        #endregion

        #region Forecast & Training

        public async Task<(DateTime? ShiftStartDate, long PendingApprovalsCount)> GetForecastHeaderDataAsync()
        {
            DateTime? shiftStartDate = null;
            long pendingCount = 0;

            await using var conn = CreateConnection();
            await conn.OpenAsync();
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

            if (HasTable("approvals"))
            {
                string statusFilter = HasColumn("approvals", "status") ? "WHERE status ILIKE 'PENDING%'" : "";
                await using var appCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM public.approvals {statusFilter};", conn);
                pendingCount += Convert.ToInt64(await appCmd.ExecuteScalarAsync() ?? 0);
            }
            else if (HasTable("training_requests"))
            {
                string statusFilter = HasColumn("training_requests", "status") ? "WHERE status ILIKE 'PENDING%'" : "";
                await using var reqCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM public.training_requests {statusFilter};", conn);
                pendingCount += Convert.ToInt64(await reqCmd.ExecuteScalarAsync() ?? 0);
            }
            else if (HasColumn("user_qualifications", "training_status"))
            {
                await using var uqCmd = new NpgsqlCommand("SELECT COUNT(*) FROM public.user_qualifications WHERE training_status ILIKE 'REQUEST%';", conn);
                pendingCount += Convert.ToInt64(await uqCmd.ExecuteScalarAsync() ?? 0);
            }

            return (shiftStartDate, pendingCount);
        }

        public async Task<List<ForecastKpiRawItem>> GetForecastKpiRawDataAsync()
        {
            var items = new List<ForecastKpiRawItem>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await EnsureSchemaLoadedAsync(conn);

            string titleExpr = GetQualTitleExpr();
            string statusExpr = GetTrainingStatusExpr();
            string dateExpr = GetTrainingDateExpr();

            string query = $@"
                SELECT 
                    uq.user_id,
                    uq.expiration_date,
                    {titleExpr} AS qual_title,
                    {statusExpr} AS status_text,
                    {dateExpr} AS training_date
                FROM public.user_qualifications uq
                LEFT JOIN public.qualification_catalog qc ON qc.id = uq.qualification_id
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
            await EnsureSchemaLoadedAsync(conn);

            string personExpr = GetUserNameExpr();
            string titleExpr = GetQualTitleExpr();
            string subnoteExpr = GetSubnoteExpr(titleExpr);
            string statusExpr = GetTrainingStatusExpr();
            string dateExpr = GetTrainingDateExpr();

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
                    {personExpr} AS person_name,
                    {titleExpr} AS cert_title,
                    {subnoteExpr} AS cert_subnote,
                    uq.expiration_date,
                    {rosterImpactExpr} AS shift_impact,
                    {statusExpr} AS status_text,
                    {dateExpr} AS training_date
                FROM public.user_qualifications uq
                JOIN public.users u ON u.id = uq.user_id
                LEFT JOIN public.qualification_catalog qc ON qc.id = uq.qualification_id
                WHERE uq.expiration_date IS NOT NULL
                ORDER BY uq.expiration_date ASC, u.id ASC;";

            await using var cmd = new NpgsqlCommand(query, conn);
            await using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                records.Add(new ForecastRawRecord(
                    UserId: reader.GetInt32(0),
                    PersonName: reader.GetString(1),
                    CertTitle: reader.GetString(2),
                    CertSubnote: reader.GetString(3),
                    ExpiryDate: reader.GetDateTime(4).Date,
                    ShiftImpact: Convert.ToInt32(reader.GetValue(5)),
                    StatusText: reader.IsDBNull(6) ? "Not scheduled" : reader.GetString(6),
                    TrainingDate: reader.IsDBNull(7) ? null : reader.GetDateTime(7)
                ));
            }

            return records;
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

            // Finds the highest serial number used so far for this certificate type (comprehends '-' as '_')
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
            // Store hyphens '-' read from the PDF as underscores '_' in PostgreSQL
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
                INSERT INTO public.user_qualifications (user_id, qualification_id, completion_date, expiration_date)
                VALUES (@userId, @qualId, @compDate, @expDate)
                ON CONFLICT (user_id, qualification_id)
                DO UPDATE SET
                    completion_date = EXCLUDED.completion_date,
                    expiration_date = EXCLUDED.expiration_date;";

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