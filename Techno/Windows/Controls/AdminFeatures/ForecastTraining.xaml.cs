using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Configuration;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Npgsql;

namespace Techno.Windows.Controls.AdminFeatures
{
    public partial class ForecastTraining : UserControl, INotifyPropertyChanged
    {
        private readonly string _connectionString;
        private int _selectedHorizonDays = 30;
        private bool _isRefreshing;
        private string _pendingApprovalsCount = "0";

        private HashSet<(string Table, string Column)>? _schemaColumns;

        public event EventHandler? RequestNavigateToApprovals;
        public ObservableCollection<ForecastItemModel> ForecastItems { get; set; } = new();

        public string PendingApprovalsCount
        {
            get => _pendingApprovalsCount;
            set
            {
                if (_pendingApprovalsCount != value)
                {
                    _pendingApprovalsCount = value;
                    OnPropertyChanged(nameof(PendingApprovalsCount));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public ForecastTraining()
        {
            InitializeComponent();
            DataContext = this;

            _connectionString = ConfigurationManager.ConnectionStrings["PostgresDb"]?.ConnectionString
                ?? "Host=localhost;Port=5432;Database=techno_db;Username=postgres;Password=supercraxi;";

            Loaded += async (s, e) => await RefreshDashboardDataAsync();
            _ = RefreshDashboardDataAsync();
        }

        public async Task RefreshDashboardDataAsync()
        {
            if (_isRefreshing) return;
            _isRefreshing = true;

            try
            {
                await EnsureSchemaLoadedAsync();
                await LoadHeaderAndApprovalsAsync();
                await LoadKpiSummariesAsync();
                await LoadForecastDataAsync(_selectedHorizonDays);
            }
            finally
            {
                _isRefreshing = false;
            }
        }

        private async void BtnHorizon_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                Btn30d.Tag = null;
                Btn60d.Tag = null;
                Btn90d.Tag = null;

                btn.Tag = "Active";

                if (btn == Btn30d) _selectedHorizonDays = 30;
                else if (btn == Btn60d) _selectedHorizonDays = 60;
                else if (btn == Btn90d) _selectedHorizonDays = 90;

                TxtTableTitle.Text = $"EXPIRED & LAPSING IN THE NEXT {_selectedHorizonDays} DAYS";
                await LoadForecastDataAsync(_selectedHorizonDays);
            }
        }

        private void BtnApprovalsHeader_Click(object sender, RoutedEventArgs e)
        {
            RequestNavigateToApprovals?.Invoke(this, EventArgs.Empty);
        }

        #region Schema Inspection Helpers

        private async Task EnsureSchemaLoadedAsync()
        {
            if (_schemaColumns != null) return;

            var cols = new HashSet<(string Table, string Column)>();
            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                const string sql = @"
                    SELECT LOWER(table_name), LOWER(column_name)
                    FROM information_schema.columns
                    WHERE table_schema = 'public';";

                using var cmd = new NpgsqlCommand(sql, conn);
                using var reader = await cmd.ExecuteReaderAsync();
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

        private static bool IsLicenceItem(string title) =>
            title.Contains("licence", StringComparison.OrdinalIgnoreCase)
            || title.Contains("license", StringComparison.OrdinalIgnoreCase)
            || title.Contains("caap", StringComparison.OrdinalIgnoreCase);

        private Brush GetSubTextBrush() =>
            TryFindResource("SubTextBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

        #endregion

        #region Read-Only Database Queries & Day-Bucket Formula

        private async Task LoadHeaderAndApprovalsAsync()
        {
            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                if (HasTable("roster_assignments") && HasColumn("roster_assignments", "work_date"))
                {
                    const string shiftDateSql = @"
                        SELECT MIN(work_date)
                        FROM public.roster_assignments
                        WHERE work_date >= (CURRENT_DATE - INTERVAL '14 days');";

                    using var shiftCmd = new NpgsqlCommand(shiftDateSql, conn);
                    var dateObj = await shiftCmd.ExecuteScalarAsync();
                    if (dateObj != null && dateObj != DBNull.Value)
                    {
                        DateTime startDate = Convert.ToDateTime(dateObj);
                        TxtShiftContext.Text = $"Shift B MNL from {startDate:d MMM yyyy}";
                    }
                }

                long pendingCount = 0;
                if (HasTable("approvals"))
                {
                    string statusFilter = HasColumn("approvals", "status") ? "WHERE status ILIKE 'PENDING%'" : "";
                    using var appCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM public.approvals {statusFilter};", conn);
                    pendingCount = Convert.ToInt64(await appCmd.ExecuteScalarAsync() ?? 0);
                }
                else if (HasTable("training_requests"))
                {
                    string statusFilter = HasColumn("training_requests", "status") ? "WHERE status ILIKE 'PENDING%'" : "";
                    using var reqCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM public.training_requests {statusFilter};", conn);
                    pendingCount = Convert.ToInt64(await reqCmd.ExecuteScalarAsync() ?? 0);
                }
                else if (HasColumn("user_qualifications", "training_status"))
                {
                    using var uqCmd = new NpgsqlCommand("SELECT COUNT(*) FROM public.user_qualifications WHERE training_status ILIKE 'REQUEST%';", conn);
                    pendingCount = Convert.ToInt64(await uqCmd.ExecuteScalarAsync() ?? 0);
                }

                PendingApprovalsCount = pendingCount.ToString();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Header/Approvals Query Error]: {ex.Message}");
            }
        }

        private async Task LoadKpiSummariesAsync()
        {
            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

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

                using var cmd = new NpgsqlCommand(query, conn);
                using var reader = await cmd.ExecuteReaderAsync();

                DateTime currentDate = DateTime.Today;
                int count30 = 0;
                int countExpired = 0;
                int countScheduled = 0;
                int countUnscheduled = 0;
                var people30 = new HashSet<int>();
                var peopleExpired = new HashSet<int>();

                while (await reader.ReadAsync())
                {
                    int userId = reader.GetInt32(0);
                    DateTime expiryDate = reader.GetDateTime(1).Date;
                    string title = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                    string status = reader.IsDBNull(3) ? "Not scheduled" : reader.GetString(3);
                    DateTime? trainingDate = reader.IsDBNull(4) ? null : reader.GetDateTime(4);

                    if (IsLicenceItem(title)) continue;

                    // Formula: (expiry date - current date)
                    int daysLeft = (expiryDate - currentDate).Days;

                    if (daysLeft < 0)
                    {
                        countExpired++;
                        peopleExpired.Add(userId);
                    }
                    else if (daysLeft <= 30)
                    {
                        count30++;
                        people30.Add(userId);
                    }

                    // Track Scheduled vs. Unscheduled across expired + 30-day items
                    if (daysLeft <= 30)
                    {
                        string normalizedStatus = status.Trim().ToLowerInvariant();
                        bool isScheduled = trainingDate.HasValue
                            || normalizedStatus.Contains("book")
                            || normalizedStatus.Contains("schedul")
                            || normalizedStatus.Contains("request")
                            || normalizedStatus.Contains("complet");

                        if (isScheduled)
                        {
                            countScheduled++;
                        }
                        else
                        {
                            countUnscheduled++;
                        }
                    }
                }

                TxtCount30d.Text = count30.ToString();
                TxtSub30d.Text = count30 > 0
                    ? $"To {currentDate.AddDays(30):d MMM}: {people30.Count} {(people30.Count == 1 ? "person" : "people")}"
                    : "No upcoming lapses";

                TxtCountExpired.Text = countExpired.ToString();
                TxtSubExpired.Text = countExpired > 0
                    ? $"Across {peopleExpired.Count} {(peopleExpired.Count == 1 ? "person" : "people")}"
                    : "No expired items";
                TxtSubExpired.Foreground = countExpired > 0
                    ? new SolidColorBrush(Color.FromRgb(0xFB, 0x71, 0x85))
                    : GetSubTextBrush();

                TxtCountScheduled.Text = countScheduled.ToString();
                TxtSubScheduled.Text = countScheduled > 0
                    ? "Booked or requested"
                    : "None booked yet";
                TxtSubScheduled.Foreground = countScheduled > 0
                    ? new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99))
                    : GetSubTextBrush();

                TxtCountUnscheduled.Text = countUnscheduled.ToString();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[KPI Query Error]: {ex.Message}");
                TxtCount30d.Text = "0";
                TxtSub30d.Text = "No upcoming lapses";
                TxtCountExpired.Text = "0";
                TxtSubExpired.Text = "No expired items";
                TxtSubExpired.Foreground = GetSubTextBrush();
                TxtCountScheduled.Text = "0";
                TxtSubScheduled.Text = "None booked yet";
                TxtSubScheduled.Foreground = GetSubTextBrush();
                TxtCountUnscheduled.Text = "0";
            }
        }

        public async Task LoadForecastDataAsync(int horizonDays)
        {
            ForecastItems.Clear();

            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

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

                using var cmd = new NpgsqlCommand(query, conn);
                using var reader = await cmd.ExecuteReaderAsync();

                DateTime currentDate = DateTime.Today;
                int totalCount = 0;
                var userFirstImpactMap = new Dictionary<int, int>();

                while (await reader.ReadAsync())
                {
                    DateTime expiryDate = reader.GetDateTime(4).Date;

                    // Formula: (expiry date - current date); includes expired (<= 0) up to horizonDays
                    int daysLeft = (expiryDate - currentDate).Days;
                    if (daysLeft > horizonDays) continue;

                    totalCount++;
                    int userId = reader.GetInt32(0);
                    string person = reader.GetString(1);
                    string title = reader.GetString(2);
                    string subnote = reader.GetString(3);
                    int impactCount = Convert.ToInt32(reader.GetValue(5));
                    string rawStatus = reader.IsDBNull(6) ? "Not scheduled" : reader.GetString(6);
                    DateTime? trainingDate = reader.IsDBNull(7) ? null : reader.GetDateTime(7);

                    DateTime effectiveStart = expiryDate < currentDate ? currentDate : expiryDate;
                    string impactText;
                    if (userFirstImpactMap.TryGetValue(userId, out int earlierImpact) && earlierImpact > 0)
                    {
                        impactText = $"Within the {earlierImpact} shift{(earlierImpact > 1 ? "s" : "")} above";
                    }
                    else
                    {
                        userFirstImpactMap[userId] = impactCount;
                        impactText = impactCount > 0
                            ? $"{impactCount} shift{(impactCount > 1 ? "s" : "")} from {effectiveStart:d MMM}"
                            : "Roster not uploaded";
                    }

                    string daysLeftText = daysLeft < 0
                        ? $"{Math.Abs(daysLeft)}d overdue"
                        : daysLeft == 0
                            ? "Today"
                            : $"{daysLeft} day{(daysLeft == 1 ? "" : "s")}";

                    bool isLicence = IsLicenceItem(title);
                    var (badgeText, bgBrush, fgBrush) = FormatStatusBadge(rawStatus, trainingDate, isLicence);

                    ForecastItems.Add(new ForecastItemModel
                    {
                        PersonName = person,
                        CertTitle = title,
                        CertSubnote = subnote,
                        ExpiryDateText = expiryDate.ToString("dd MMM yyyy"),
                        DaysLeftText = daysLeftText,
                        RosterImpactText = impactText,
                        StatusBadgeText = badgeText,
                        BadgeBgBrush = bgBrush,
                        BadgeFgBrush = fgBrush
                    });
                }

                TxtTableCountBadge.Text = $"({totalCount} item{(totalCount == 1 ? "" : "s")})";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Forecast Query Error]: {ex.Message}");
                TxtTableCountBadge.Text = "(0 items)";
            }
        }

        private (string text, Brush bg, Brush fg) FormatStatusBadge(string status, DateTime? date, bool isLicence)
        {
            string normalized = status.Trim().ToLowerInvariant();

            if (normalized.Contains("book") || normalized.Contains("schedul"))
            {
                string label = date.HasValue ? $"Booked {date.Value:d MMM}" : "Booked";
                return (label, new SolidColorBrush(Color.FromRgb(0x06, 0x4E, 0x3B)), new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99)));
            }

            if (normalized.Contains("renew") || isLicence)
            {
                return ("Renew with CAAP", new SolidColorBrush(Color.FromRgb(0x45, 0x30, 0x11)), new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)));
            }

            if (normalized.Contains("request"))
            {
                string label = date.HasValue ? $"Requested {date.Value:d MMM}" : "Requested";
                return (label, new SolidColorBrush(Color.FromRgb(0x0C, 0x4A, 0x6E)), new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)));
            }

            return ("Not scheduled", new SolidColorBrush(Color.FromRgb(0x3B, 0x1E, 0x22)), new SolidColorBrush(Color.FromRgb(0xFB, 0x71, 0x85)));
        }

        #endregion
    }

    public class ForecastItemModel
    {
        public string PersonName { get; set; } = string.Empty;
        public string CertTitle { get; set; } = string.Empty;
        public string CertSubnote { get; set; } = string.Empty;
        public string ExpiryDateText { get; set; } = string.Empty;
        public string DaysLeftText { get; set; } = string.Empty;
        public string RosterImpactText { get; set; } = string.Empty;
        public string StatusBadgeText { get; set; } = string.Empty;
        public Brush BadgeBgBrush { get; set; } = Brushes.Transparent;
        public Brush BadgeFgBrush { get; set; } = Brushes.White;
    }
}