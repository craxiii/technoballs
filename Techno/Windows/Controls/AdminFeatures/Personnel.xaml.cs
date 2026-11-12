using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Configuration;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Npgsql;

namespace Techno.Windows.Controls.AdminFeatures
{
    public partial class Personnel : UserControl, INotifyPropertyChanged
    {
        private readonly string _connectionString;
        private readonly List<PersonnelNodeModel> _allPersonnel = new();
        private bool _isDivisionExpanded = true;
        private int _expiredLicensesCount;

        private static readonly string[] PreferredAuthOrder =
        {
            "RTS", "IA", "CS", "EGR", "MR", "MS", "NCS", "AMT"
        };

        private static readonly HashSet<string> GenericRoleNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "MECHANIC", "MECHANICS", "ADMIN", "ADMINISTRATOR", "MANAGER",
            "SHIFT MANAGER", "USER", "GUEST", "STAFF", "TECHNICIAN", "EMPLOYEE"
        };

        private static readonly Dictionary<string, (string Title, string Description)> AuthorizationMetadata =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["RTS"] = ("Release to Service Authorizers", "Sign the final release of aircraft to service"),
                ["IA"] = ("Inspection Authority Holders", "Independent / required inspection items"),
                ["CS"] = ("Certifying Staff", "Certify maintenance work as complete"),
                ["EGR"] = ("Engine Ground Run Mechanics", "Authorized to run engines on the ground"),
                ["MR"] = ("Maintenance Release Mechanics", "Release work within their scope"),
                ["MS"] = ("Maintenance Specialists", "Specialist and support maintenance"),
                ["NCS"] = ("Non-Certifying Staff", "Support and assist with maintenance tasks under supervision"),
                ["AMT"] = ("Aircraft Maintenance Technicians", "Licensed aircraft maintenance personnel")
            };

        public ObservableCollection<AuthorizationGroupModel> AuthorizationGroups { get; set; } = new();

        public int ExpiredLicensesCount
        {
            get => _expiredLicensesCount;
            private set
            {
                if (_expiredLicensesCount != value)
                {
                    _expiredLicensesCount = value;
                    OnPropertyChanged(nameof(ExpiredLicensesCount));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public Personnel()
        {
            InitializeComponent();
            DataContext = this;

            _connectionString = ConfigurationManager.ConnectionStrings["PostgresDb"]?.ConnectionString
                ?? "Host=localhost;Port=5432;Database=techno_db;Username=postgres;Password=supercraxi;";

            Loaded += async (s, e) => await LoadPersonnelAsync();
        }

        public async Task LoadPersonnelAsync()
        {
            _allPersonnel.Clear();

            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                bool hasUserQuals = false;
                using (var checkCmd = new NpgsqlCommand(
                    "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'user_qualifications' AND column_name = 'expiration_date');",
                    conn))
                {
                    hasUserQuals = Convert.ToBoolean(await checkCmd.ExecuteScalarAsync());
                }

                string query = hasUserQuals
                    ? @"
                        SELECT 
                            u.id,
                            COALESCE(NULLIF(TRIM(u.full_name), ''), u.username, 'Mechanic #' || u.id::text) AS full_name,
                            UPPER(TRIM(COALESCE(u.primary_role, ''))) AS capability_code,
                            TRIM(COALESCE(u.amt_license, '')) AS amt_license,
                            MIN(uq.expiration_date) AS earliest_expiry,
                            COUNT(DISTINCT uq.id) AS total_certs
                        FROM public.users u
                        LEFT JOIN public.user_qualifications uq ON uq.user_id = u.id
                        GROUP BY u.id, u.full_name, u.username, u.primary_role, u.amt_license
                        ORDER BY u.id ASC;"
                    : @"
                        SELECT 
                            u.id,
                            COALESCE(NULLIF(TRIM(u.full_name), ''), u.username, 'Mechanic #' || u.id::text) AS full_name,
                            UPPER(TRIM(COALESCE(u.primary_role, ''))) AS capability_code,
                            TRIM(COALESCE(u.amt_license, '')) AS amt_license,
                            NULL::date AS earliest_expiry,
                            0 AS total_certs
                        FROM public.users u
                        ORDER BY u.id ASC;";

                using var cmd = new NpgsqlCommand(query, conn);
                using var reader = await cmd.ExecuteReaderAsync();

                DateTime today = DateTime.Today;

                while (await reader.ReadAsync())
                {
                    int id = reader.GetInt32(0);
                    string fullName = reader.GetString(1).Trim();
                    string rawCapability = reader.IsDBNull(2) ? string.Empty : reader.GetString(2).Trim();
                    string amtLicense = reader.IsDBNull(3) ? string.Empty : reader.GetString(3).Trim();
                    DateTime? earliestExpiry = reader.IsDBNull(4) ? null : reader.GetDateTime(4).Date;
                    int certCount = Convert.ToInt32(reader.GetValue(5));

                    if (string.IsNullOrWhiteSpace(amtLicense))
                        amtLicense = "No AMT License";

                    // Exclude Executive Board members from Operations & Maintenance Division
                    if (fullName.Equals("Joshua Ingente", StringComparison.OrdinalIgnoreCase)
                        || fullName.Equals("Cary Catangay", StringComparison.OrdinalIgnoreCase)
                        || fullName.Equals("Craxi Concepcion", StringComparison.OrdinalIgnoreCase)
                        || fullName.Equals("Leandro Gonzales", StringComparison.OrdinalIgnoreCase)
                        || fullName.Equals("Marvin Sobremonte", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string capabilityCode = NormalizeCapabilityCode(rawCapability);
                    if (string.IsNullOrWhiteSpace(capabilityCode))
                        capabilityCode = "AMT";

                    var (authTitle, _) = GetAuthorizationInfo(capabilityCode);

                    string status = "Valid";
                    Brush statusBrush = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));
                    string summary = certCount > 0
                        ? $"All {certCount} tracked qualification(s) are currently valid."
                        : "Active maintenance personnel on roster.";

                    if (earliestExpiry.HasValue)
                    {
                        int daysLeft = (earliestExpiry.Value - today).Days;
                        if (daysLeft < 0)
                        {
                            status = "Expired";
                            statusBrush = new SolidColorBrush(Color.FromRgb(0xFB, 0x71, 0x85));
                            summary = $"Earliest qualification/license expired {Math.Abs(daysLeft)} day(s) ago on {earliestExpiry.Value:dd MMM yyyy}.";
                        }
                        else if (daysLeft <= 30)
                        {
                            status = "Expiring Soon";
                            statusBrush = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
                            summary = $"Next qualification/license lapses in {daysLeft} day(s) on {earliestExpiry.Value:dd MMM yyyy}.";
                        }
                        else
                        {
                            summary = $"Valid for {daysLeft} day(s) (next renewal: {earliestExpiry.Value:dd MMM yyyy}).";
                        }
                    }

                    _allPersonnel.Add(new PersonnelNodeModel
                    {
                        Id = id,
                        FullName = fullName,
                        Initials = GetInitials(fullName),
                        AuthCode = capabilityCode,
                        AuthTitle = authTitle,
                        AmtLicense = amtLicense,
                        Status = status,
                        StatusUpper = status.ToUpperInvariant(),
                        StatusBrush = statusBrush,
                        DivisionInfo = $"{authTitle} ({capabilityCode}) • Operations & Maintenance Division",
                        CertCountText = certCount > 0 ? $"{certCount} Active" : "None Logged",
                        NextExpiryText = earliestExpiry.HasValue ? earliestExpiry.Value.ToString("dd MMM yyyy") : "N/A",
                        SummaryText = summary
                    });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to load personnel: {ex.Message}", "Personnel Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            ExpiredLicensesCount = _allPersonnel.Count(p => p.Status == "Expired");
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string query = (TxtSearchPersonnel.Text ?? string.Empty).Trim();
            bool isSearching = !string.IsNullOrEmpty(query);
            TxtSearchPlaceholder.Visibility = isSearching ? Visibility.Collapsed : Visibility.Visible;

            var matches = (!isSearching
                ? _allPersonnel
                : _allPersonnel.Where(p =>
                    p.FullName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || p.AmtLicense.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || p.AuthCode.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || p.AuthTitle.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || p.Status.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            var collapsedCodes = new HashSet<string>(
                AuthorizationGroups.Where(g => !g.IsExpanded).Select(g => g.AuthCode),
                StringComparer.OrdinalIgnoreCase);

            AuthorizationGroups.Clear();

            var grouped = matches
                .GroupBy(p => string.IsNullOrWhiteSpace(p.AuthCode) ? "AMT" : p.AuthCode.Trim().ToUpperInvariant())
                .OrderBy(g => GetAuthorizationSortRank(g.Key))
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var group in grouped)
            {
                var members = new ObservableCollection<PersonnelNodeModel>(
                    group.OrderBy(m => m.FullName, StringComparer.OrdinalIgnoreCase));

                int attentionCount = members.Count(m => m.Status != "Valid");
                var (title, desc) = GetAuthorizationInfo(group.Key);

                AuthorizationGroups.Add(new AuthorizationGroupModel
                {
                    AuthCode = group.Key,
                    AuthTitle = title,
                    AuthDescription = desc,
                    CountText = members.Count.ToString(),
                    AttentionCount = attentionCount,
                    AttentionText = $"{attentionCount} need attention",
                    Members = members,
                    IsExpanded = isSearching || !collapsedCodes.Contains(group.Key)
                });
            }

            TxtDivisionHeader.Text = "OPERATIONS & MAINTENANCE DIVISION";
        }

        private static string NormalizeCapabilityCode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            string upper = raw.Trim().ToUpperInvariant();
            if (GenericRoleNames.Contains(upper)) return string.Empty;

            if (upper == "RTS" || upper.Contains("RELEASE TO SERVICE")) return "RTS";
            if (upper == "IA" || upper.Contains("INSPECTION AUTHORITY")) return "IA";
            if (upper == "NCS" || upper.Contains("NON-CERTIFYING") || upper.Contains("NON CERTIFYING")) return "NCS";
            if (upper == "CS" || upper.Contains("CERTIFYING STAFF")) return "CS";
            if (upper == "EGR" || upper.Contains("ENGINE GROUND RUN")) return "EGR";
            if (upper == "MR" || upper.Contains("MAINTENANCE RELEASE")) return "MR";
            if (upper == "MS" || upper.Contains("MAINTENANCE SPECIALIST")) return "MS";

            return upper;
        }

        private static (string Title, string Description) GetAuthorizationInfo(string authCode)
        {
            if (AuthorizationMetadata.TryGetValue(authCode, out var info))
                return info;

            return ($"{authCode} Authorized Personnel", $"Personnel holding {authCode} capability");
        }

        private static int GetAuthorizationSortRank(string authCodeUpper)
        {
            int idx = Array.IndexOf(PreferredAuthOrder, authCodeUpper);
            return idx >= 0 ? idx : PreferredAuthOrder.Length;
        }

        private void TxtSearchPersonnel_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

        private void BtnToggleDivision_Click(object sender, RoutedEventArgs e)
        {
            _isDivisionExpanded = !_isDivisionExpanded;
            AuthorizationGroupsItemsControl.Visibility = _isDivisionExpanded ? Visibility.Visible : Visibility.Collapsed;
            TxtDivisionChevron.Text = _isDivisionExpanded ? "⌄" : "›";
        }

        private void BtnToggleAuthorizationGroup_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is AuthorizationGroupModel group)
            {
                group.IsExpanded = !group.IsExpanded;
            }
        }

        private void BtnExecutiveNode_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string key) return;

            switch (key)
            {
                case "CEO":
                    ShowExecutiveModal("JI", "Joshua Ingente", "CEO",
                        accentColor: Color.FromRgb(0xD4, 0xA3, 0x4A),
                        borderColor: Color.FromRgb(0x9C, 0x7B, 0x3E),
                        badgeBg: Color.FromRgb(0x2B, 0x24, 0x16),
                        roleTitle: "Founder & Project Lead",
                        execId: "EXEC-001",
                        summary: "Founder and Chief Executive Officer leading product vision, station governance, and overall CertiFlight project direction.");
                    break;

                case "COO":
                    ShowExecutiveModal("CC", "Craxi Concepcion", "COO",
                        accentColor: Color.FromRgb(0x7C, 0x9E, 0xC9),
                        borderColor: Color.FromRgb(0x49, 0x64, 0x8A),
                        badgeBg: Color.FromRgb(0x18, 0x23, 0x33),
                        roleTitle: "Lead Full-Stack Software Engineer",
                        execId: "EXEC-002",
                        summary: "Lead Full-Stack Software Engineer and COO overseeing end-to-end system architecture, database engineering, and operational readiness.");
                    break;

                case "CFO":
                    ShowExecutiveModal("LG", "Leandro Gonzales", "CFO",
                        accentColor: Color.FromRgb(0x94, 0x8E, 0xC2),
                        borderColor: Color.FromRgb(0x5A, 0x55, 0x82),
                        badgeBg: Color.FromRgb(0x20, 0x1E, 0x33),
                        roleTitle: "Frontend Developer, UI Designer & Data Analyst",
                        execId: "EXEC-003",
                        summary: "Chief Financial Officer leading frontend development, UI design, and workforce qualification data analytics.");
                    break;

                case "CMO":
                    ShowExecutiveModal("CC", "Cary Catangay", "CMO",
                        accentColor: Color.FromRgb(0x7E, 0xA3, 0x9B),
                        borderColor: Color.FromRgb(0x49, 0x6B, 0x64),
                        badgeBg: Color.FromRgb(0x18, 0x26, 0x23),
                        roleTitle: "Roster Operations & Workforce Planning Lead",
                        execId: "EXEC-004",
                        summary: "Chief Maintenance Officer overseeing shift roster scheduling, coverage rules, and operational workforce planning.");
                    break;

                case "CSO":
                    ShowExecutiveModal("MS", "Marvin Sobremonte", "CSO",
                        accentColor: Color.FromRgb(0xB3, 0x82, 0x8B),
                        borderColor: Color.FromRgb(0x75, 0x52, 0x59),
                        badgeBg: Color.FromRgb(0x29, 0x1C, 0x1F),
                        roleTitle: "Safety Compliance & Brand Marketing Lead",
                        execId: "EXEC-005",
                        summary: "Chief Safety Officer overseeing aviation safety standards, quality compliance, and CertiFlight brand marketing.");
                    break;
            }
        }

        private void ShowExecutiveModal(
            string initials, string name, string titleBadge,
            Color accentColor, Color borderColor, Color badgeBg,
            string roleTitle, string execId, string summary)
        {
            var textBrush = new SolidColorBrush(accentColor);
            var ringBrush = new SolidColorBrush(borderColor);

            ModalTopAccentBar.Background = ringBrush;
            TxtModalInitials.Text = initials;
            TxtModalInitials.Foreground = textBrush;
            ModalAvatarBorder.BorderBrush = ringBrush;

            TxtModalName.Text = name;
            TxtModalRole.Text = titleBadge;
            TxtModalStatus.Text = "EXECUTIVE BOARD";
            TxtModalStatus.Foreground = textBrush;
            ModalStatusBadge.Background = new SolidColorBrush(badgeBg);

            TxtModalSectionLabel.Text = "Role";
            TxtModalDivision.Text = roleTitle;
            TxtModalDivision.Margin = new Thickness(12, 3, 0, 14);

            ExecIdPanel.Visibility = Visibility.Visible;
            MechanicStatsGrid.Visibility = Visibility.Collapsed;
            TxtExecIdValue.Text = execId;

            TxtModalSummary.Text = summary;
            ProfileModalOverlay.Visibility = Visibility.Visible;
        }

        private void BtnPersonCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not PersonnelNodeModel person) return;

            var (accent, badgeBg) = person.Status switch
            {
                "Expired" => (Color.FromRgb(0xFB, 0x71, 0x85), Color.FromRgb(0x3B, 0x1E, 0x22)),
                "Expiring Soon" => (Color.FromRgb(0xFB, 0xBF, 0x24), Color.FromRgb(0x45, 0x30, 0x11)),
                _ => (Color.FromRgb(0x34, 0xD3, 0x99), Color.FromRgb(0x06, 0x4E, 0x3B))
            };

            var accentBrush = new SolidColorBrush(accent);
            ModalTopAccentBar.Background = accentBrush;
            TxtModalInitials.Text = person.Initials;
            TxtModalInitials.Foreground = accentBrush;
            ModalAvatarBorder.BorderBrush = accentBrush;

            TxtModalName.Text = person.FullName;
            TxtModalRole.Text = person.AuthCode;
            TxtModalStatus.Text = person.StatusUpper;
            TxtModalStatus.Foreground = accentBrush;
            ModalStatusBadge.Background = new SolidColorBrush(badgeBg);

            TxtModalSectionLabel.Text = "Capability & Division";
            TxtModalDivision.Text = person.DivisionInfo;
            TxtModalDivision.Margin = new Thickness(0, 4, 0, 14);

            ExecIdPanel.Visibility = Visibility.Collapsed;
            MechanicStatsGrid.Visibility = Visibility.Visible;
            TxtCol1Value.Text = person.AmtLicense;
            TxtCol2Value.Text = person.CertCountText;
            TxtCol3Value.Text = person.NextExpiryText;

            TxtModalSummary.Text = person.SummaryText;
            ProfileModalOverlay.Visibility = Visibility.Visible;
        }

        private void BtnCloseProfile_Click(object sender, RoutedEventArgs e) =>
            ProfileModalOverlay.Visibility = Visibility.Collapsed;

        private void ProfileModalOverlay_MouseDown(object sender, MouseButtonEventArgs e) =>
            ProfileModalOverlay.Visibility = Visibility.Collapsed;

        private void ProfileModalCard_MouseDown(object sender, MouseButtonEventArgs e) =>
            e.Handled = true;

        private static string GetInitials(string fullName)
        {
            var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "??";
            if (parts.Length == 1) return parts[0].Substring(0, Math.Min(2, parts[0].Length)).ToUpperInvariant();
            return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
        }
    }

    public class AuthorizationGroupModel : INotifyPropertyChanged
    {
        private bool _isExpanded = true;

        public string AuthCode { get; set; } = string.Empty;
        public string AuthTitle { get; set; } = string.Empty;
        public string AuthDescription { get; set; } = string.Empty;
        public string CountText { get; set; } = string.Empty;
        public int AttentionCount { get; set; }
        public string AttentionText { get; set; } = string.Empty;
        public Visibility AttentionVisibility => AttentionCount > 0 ? Visibility.Visible : Visibility.Collapsed;

        public ObservableCollection<PersonnelNodeModel> Members { get; set; } = new();

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded != value)
                {
                    _isExpanded = value;
                    OnPropertyChanged(nameof(IsExpanded));
                    OnPropertyChanged(nameof(ChevronGlyph));
                    OnPropertyChanged(nameof(GroupVisibility));
                }
            }
        }

        public string ChevronGlyph => _isExpanded ? "⌄" : "›";
        public Visibility GroupVisibility => _isExpanded ? Visibility.Visible : Visibility.Collapsed;

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class PersonnelNodeModel
    {
        public int Id { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Initials { get; set; } = string.Empty;
        public string AuthCode { get; set; } = string.Empty;
        public string AuthTitle { get; set; } = string.Empty;
        public string AmtLicense { get; set; } = string.Empty;
        public string Status { get; set; } = "Valid";
        public string StatusUpper { get; set; } = "VALID";
        public Brush StatusBrush { get; set; } = Brushes.LimeGreen;
        public string DivisionInfo { get; set; } = string.Empty;
        public string CertCountText { get; set; } = string.Empty;
        public string NextExpiryText { get; set; } = string.Empty;
        public string SummaryText { get; set; } = string.Empty;
    }
}