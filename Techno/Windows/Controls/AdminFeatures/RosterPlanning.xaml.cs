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
using Techno.Models;
using Techno.Services;

namespace Techno.Windows.Controls.AdminFeatures
{
    public partial class RosterPlanning : UserControl, INotifyPropertyChanged
    {
        private readonly string _connectionString;
        private DateTime _currentWeekStart;

        public ObservableCollection<MechanicRosterRow> MechanicRows { get; set; } = new();
        public ObservableCollection<QualificationAlert> QualificationAlerts { get; set; } = new();
        public ObservableCollection<DayCoverage> WeekDays { get; set; } = new();

        public event EventHandler? RequestNavigateToForecast;

        // Multi-Certificate Modal State
        private QualificationAlert? _currentAlert;
        private List<ExpiredCertDetail> _currentExpiredCerts = new();
        private int _currentCertIndex = 0;
        private Panel? _windowHostPanel;

        public string CurrentWeekRangeText => $"{_currentWeekStart:MMM d} - {_currentWeekStart.AddDays(6):MMM d}";

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public RosterPlanning()
        {
            InitializeComponent();
            DataContext = this;

            _connectionString = ConfigurationManager.ConnectionStrings["PostgresDb"]?.ConnectionString
                ?? "Host=localhost;Port=5432;Database=techno_db;Username=postgres;Password=supercraxi;";

            _currentWeekStart = new DateTime(2026, 11, 9);

            Unloaded += RosterPlanning_Unloaded;
            _ = LoadRosterDataAsync();
        }

        private void RosterPlanning_Unloaded(object sender, RoutedEventArgs e)
        {
            // Restore modal overlay back into RosterRootGrid when switching views
            if (_windowHostPanel != null && ExpiredModalOverlay.Parent == _windowHostPanel)
            {
                ExpiredModalOverlay.Visibility = Visibility.Collapsed;
                _windowHostPanel.Children.Remove(ExpiredModalOverlay);
                RosterRootGrid.Children.Add(ExpiredModalOverlay);
                _windowHostPanel = null;
            }
        }

        private Panel? FindOutermostWindowPanel()
        {
            var parentWindow = Window.GetWindow(this);
            if (parentWindow == null) return null;

            if (parentWindow.Content is Panel directPanel)
                return directPanel;

            if (parentWindow.Content is Decorator decorator && decorator.Child is Panel childPanel)
                return childPanel;

            Panel? outermost = null;
            DependencyObject current = this;
            while (current != null)
            {
                current = VisualTreeHelper.GetParent(current);
                if (current is Panel p)
                {
                    outermost = p;
                }
            }
            return outermost;
        }

        private void PromoteModalOverlayToFullWindow()
        {
            var rootPanel = FindOutermostWindowPanel();
            if (rootPanel != null && ExpiredModalOverlay.Parent != rootPanel)
            {
                if (ExpiredModalOverlay.Parent is Panel currentParent)
                {
                    currentParent.Children.Remove(ExpiredModalOverlay);
                }

                Thickness marginOffset = new Thickness(0);
                if (Window.GetWindow(this)?.Content is Border outerBorder && outerBorder.Padding != new Thickness(0))
                {
                    marginOffset = new Thickness(
                        -outerBorder.Padding.Left,
                        -outerBorder.Padding.Top,
                        -outerBorder.Padding.Right,
                        -outerBorder.Padding.Bottom);
                }

                ExpiredModalOverlay.Margin = marginOffset;
                ExpiredModalOverlay.HorizontalAlignment = HorizontalAlignment.Stretch;
                ExpiredModalOverlay.VerticalAlignment = VerticalAlignment.Stretch;

                if (rootPanel is Grid rootGrid)
                {
                    Grid.SetRow(ExpiredModalOverlay, 0);
                    Grid.SetColumn(ExpiredModalOverlay, 0);
                    Grid.SetRowSpan(ExpiredModalOverlay, Math.Max(1, rootGrid.RowDefinitions.Count));
                    Grid.SetColumnSpan(ExpiredModalOverlay, Math.Max(1, rootGrid.ColumnDefinitions.Count));
                }

                Panel.SetZIndex(ExpiredModalOverlay, 9999);
                rootPanel.Children.Add(ExpiredModalOverlay);
                _windowHostPanel = rootPanel;
            }
        }
        public async Task LoadRosterDataAsync()
        {
            MechanicRows.Clear();
            QualificationAlerts.Clear();

            string[] dayNames = { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" };
            if (WeekDays.Count == 0)
            {
                for (int i = 0; i < 7; i++)
                {
                    DateTime d = _currentWeekStart.AddDays(i);
                    WeekDays.Add(new DayCoverage
                    {
                        Date = d,
                        DayName = dayNames[i],
                        DayNumber = d.Day
                    });
                }
            }
            else
            {
                for (int i = 0; i < 7; i++)
                {
                    DateTime d = _currentWeekStart.AddDays(i);
                    WeekDays[i].Date = d;
                    WeekDays[i].DayName = dayNames[i];
                    WeekDays[i].DayNumber = d.Day;
                }
            }

            OnPropertyChanged(nameof(CurrentWeekRangeText));

            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                // 1. Query BOTH expired and expiring-soon certificates grouped by user_id
                var alertCertsMap = new Dictionary<int, List<ExpiredCertDetail>>();
                const string alertCertsQuery = @"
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

                using (var certCmd = new NpgsqlCommand(alertCertsQuery, conn))
                using (var certReader = await certCmd.ExecuteReaderAsync())
                {
                    while (await certReader.ReadAsync())
                    {
                        int uid = certReader.GetInt32(0);
                        var detail = new ExpiredCertDetail
                        {
                            CertId = certReader.GetString(1),
                            IssuedDate = certReader.IsDBNull(2) ? null : certReader.GetDateTime(2),
                            ExpiryDate = certReader.IsDBNull(3) ? null : certReader.GetDateTime(3)
                        };

                        if (!alertCertsMap.ContainsKey(uid))
                        {
                            alertCertsMap[uid] = new List<ExpiredCertDetail>();
                        }
                        alertCertsMap[uid].Add(detail);
                    }
                }

                // 2. Query mechanic roster records & assigned shift
                const string userQuery = @"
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

                using var cmd = new NpgsqlCommand(userQuery, conn);
                using var reader = await cmd.ExecuteReaderAsync();

                var tempRows = new List<MechanicRosterRow>();
                var unsortedAlerts = new List<(QualificationAlert Alert, bool IsExpiringSoon, int ExpiredCount, DateTime EarliestExpiry)>();

                while (await reader.ReadAsync())
                {
                    var row = new MechanicRosterRow
                    {
                        UserId = reader.GetInt32(0),
                        FullName = reader.GetString(1),
                        PrimaryRole = reader.IsDBNull(2) ? "NCS" : reader.GetString(2),
                        QualificationStatus = reader.IsDBNull(3) ? "VALID" : reader.GetString(3),
                        IsCoreExpired = !reader.IsDBNull(4) && reader.GetBoolean(4)
                    };

                    tempRows.Add(row);

                    if (!row.QualificationStatus.Equals("VALID", StringComparison.OrdinalIgnoreCase))
                    {
                        var allCerts = alertCertsMap.TryGetValue(row.UserId, out var certs) ? certs : new List<ExpiredCertDetail>();
                        bool isExpiringSoon = row.QualificationStatus.Contains("EXPIRING", StringComparison.OrdinalIgnoreCase);

                        // Separate expired certs vs upcoming certs for accurate counts & modal items
                        var relevantCerts = isExpiringSoon
                            ? allCerts.Where(c => !c.ExpiryDate.HasValue || c.ExpiryDate.Value.Date >= DateTime.Today).ToList()
                            : allCerts.Where(c => c.ExpiryDate.HasValue && c.ExpiryDate.Value.Date < DateTime.Today).ToList();

                        if (relevantCerts.Count == 0)
                        {
                            relevantCerts = allCerts;
                        }

                        var firstCert = relevantCerts.FirstOrDefault();
                        int expiredCount = isExpiringSoon ? 0 : Math.Max(1, relevantCerts.Count);
                        DateTime earliestExpiry = relevantCerts
                            .Where(c => c.ExpiryDate.HasValue)
                            .Select(c => c.ExpiryDate!.Value)
                            .DefaultIfEmpty(DateTime.MaxValue)
                            .Min();

                        string badgeStatus = isExpiringSoon
                            ? "Expiring Soon"
                            : (expiredCount > 1 ? $"{expiredCount} EXPIRED" : "EXPIRED");

                        var alert = new QualificationAlert
                        {
                            UserId = row.UserId,
                            FullName = row.FullName,
                            PrimaryRole = row.PrimaryRole,
                            Status = badgeStatus,
                            AmtLicense = reader.IsDBNull(5) ? $"AMT-{row.UserId:D5}" : reader.GetString(5),
                            CertId = firstCert?.CertId ?? "L2_LINE_MAINT",
                            IssuedDate = firstCert?.IssuedDate,
                            ExpiryDate = firstCert?.ExpiryDate,
                            AffectedShift = reader.IsDBNull(6) ? "Off (Wed)" : reader.GetString(6),
                            ExpiredCertificates = relevantCerts
                        };

                        unsortedAlerts.Add((alert, isExpiringSoon, expiredCount, earliestExpiry));
                    }
                }
                reader.Close();

                // Sort: 1) Expired before Expiring Soon, 2) Most expired count first, 3) Soonest expiry to farthest
                var sortedAlerts = unsortedAlerts
                    .OrderBy(x => x.IsExpiringSoon ? 1 : 0)
                    .ThenByDescending(x => x.ExpiredCount)
                    .ThenBy(x => x.EarliestExpiry)
                    .Select(x => x.Alert);

                foreach (var alert in sortedAlerts)
                {
                    QualificationAlerts.Add(alert);
                }

                DateTime weekEnd = _currentWeekStart.AddDays(6);
                const string shiftQuery = @"
                    SELECT user_id, work_date, shift_type 
                    FROM roster_assignments 
                    WHERE work_date BETWEEN @startDate AND @endDate;";

                using var shiftCmd = new NpgsqlCommand(shiftQuery, conn);
                shiftCmd.Parameters.AddWithValue("startDate", _currentWeekStart);
                shiftCmd.Parameters.AddWithValue("endDate", weekEnd);

                using var shiftReader = await shiftCmd.ExecuteReaderAsync();
                var shiftMap = new Dictionary<(int userId, DateTime date), string>();

                while (await shiftReader.ReadAsync())
                {
                    int uid = shiftReader.GetInt32(0);
                    DateTime date = shiftReader.GetDateTime(1).Date;
                    string shift = shiftReader.GetString(2);
                    shiftMap[(uid, date)] = shift;
                }

                foreach (var row in tempRows)
                {
                    for (int i = 0; i < 7; i++)
                    {
                        DateTime date = _currentWeekStart.AddDays(i).Date;
                        string savedShift = shiftMap.TryGetValue((row.UserId, date), out var s) ? s : "Off";
                        row.Days[i].SelectedShift = savedShift;

                        row.Days[i].PropertyChanged += (sender, e) =>
                        {
                            if (e.PropertyName == nameof(MechanicDayShift.SelectedShift))
                            {
                                RunValidation();
                            }
                        };
                    }
                    MechanicRows.Add(row);
                }

                RunValidation();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DB Load Error: {ex.Message}");
                RunValidation();
            }
        }

        private async void BtnPublishRoster_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();
                using var transaction = await conn.BeginTransactionAsync();

                const string upsertQuery = @"
                    INSERT INTO roster_assignments (user_id, work_date, shift_type, updated_at)
                    VALUES (@userId, @workDate, @shiftType, CURRENT_TIMESTAMP)
                    ON CONFLICT (user_id, work_date) 
                    DO UPDATE SET shift_type = EXCLUDED.shift_type, updated_at = CURRENT_TIMESTAMP;";

                foreach (var row in MechanicRows)
                {
                    for (int i = 0; i < 7; i++)
                    {
                        DateTime date = _currentWeekStart.AddDays(i).Date;
                        string shift = row.Days[i].SelectedShift;

                        using var cmd = new NpgsqlCommand(upsertQuery, conn, transaction);
                        cmd.Parameters.AddWithValue("userId", row.UserId);
                        cmd.Parameters.AddWithValue("workDate", date);
                        cmd.Parameters.AddWithValue("shiftType", shift);

                        await cmd.ExecuteNonQueryAsync();
                    }
                }

                await transaction.CommitAsync();
                MessageBox.Show("Roster published and saved to database successfully!", "Roster Published", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to publish roster: {ex.Message}", "Database Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RunValidation()
        {
            ShiftValidationEngine.EvaluateWeeklyCoverage(
                MechanicRows.ToList(),
                WeekDays,
                out List<string> ruleWarnings
            );
        }

        private async void BtnPrevWeek_Click(object sender, RoutedEventArgs e)
        {
            _currentWeekStart = _currentWeekStart.AddDays(-7);
            await LoadRosterDataAsync();
        }

        private async void BtnNextWeek_Click(object sender, RoutedEventArgs e)
        {
            _currentWeekStart = _currentWeekStart.AddDays(7);
            await LoadRosterDataAsync();
        }

        private void AlertCard_Click(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is QualificationAlert alert)
            {
                ShowExpiredModal(alert);
            }
        }

        #region Expired & Expiring Soon Mechanic Popout Modal

        public void ShowExpiredModal(QualificationAlert alert)
        {
            if (alert == null) return;

            _currentAlert = alert;
            TxtModalMechanicName.Text = string.IsNullOrEmpty(alert.FullName) ? "Victor Sy" : alert.FullName;
            TxtModalRole.Text = string.IsNullOrEmpty(alert.PrimaryRole) ? "MR" : alert.PrimaryRole;
            TxtModalAmtLicense.Text = string.IsNullOrEmpty(alert.AmtLicense) ? $"AMT-{26000 + alert.UserId}" : alert.AmtLicense;

            _currentExpiredCerts = alert.ExpiredCertificates ?? new List<ExpiredCertDetail>();
            _currentCertIndex = 0;

            bool isExpiringSoon = alert.Status.Contains("Expiring", StringComparison.OrdinalIgnoreCase);

            if (isExpiringSoon)
            {
                TxtModalAvatarIcon.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#805833"));
                ModalStatusPill.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#805833"));
                TxtModalExpiredBadge.Foreground = Brushes.White;
                TxtModalExpiredBadge.Text = "Expiring Soon";
            }
            else
            {
                int totalExpired = _currentExpiredCerts.Count;
                TxtModalAvatarIcon.Foreground = (SolidColorBrush)FindResource("SubTextBrush");
                ModalStatusPill.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4C1D24"));
                TxtModalExpiredBadge.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FB7185"));
                TxtModalExpiredBadge.Text = totalExpired > 1 ? $"{totalExpired} EXPIRED" : "EXPIRED";
            }

            DisplayCurrentCertificate();

            // Promote overlay to the top-level Window container so the backdrop covers sidebars too
            PromoteModalOverlayToFullWindow();
            ExpiredModalOverlay.Visibility = Visibility.Visible;
        }

        private void DisplayCurrentCertificate()
        {
            bool isExpiringSoon = _currentAlert?.Status.Contains("Expiring", StringComparison.OrdinalIgnoreCase) ?? false;

            if (_currentExpiredCerts.Count == 0)
            {
                TxtModalCertId.Text = "N/A";
                TxtModalIssuedDate.Text = "N/A";
                TxtModalValidUntil.Text = "N/A";
                TxtModalDurationPrefix.Text = isExpiringSoon ? "Expiring in " : "Overdue by ";
                TxtModalOverdueDays.Text = "N/A";
                BtnPrevCert.Visibility = Visibility.Collapsed;
                BtnNextCert.Visibility = Visibility.Collapsed;
                ApplyModalVariantStyle(isExpiringSoon, null);
                return;
            }

            var cert = _currentExpiredCerts[_currentCertIndex];
            TxtModalCertId.Text = string.IsNullOrEmpty(cert.CertId) ? "N/A" : cert.CertId;
            TxtModalIssuedDate.Text = cert.IssuedDate.HasValue ? cert.IssuedDate.Value.ToString("MMMM d, yyyy") : "N/A";
            TxtModalValidUntil.Text = cert.ExpiryDate.HasValue ? cert.ExpiryDate.Value.ToString("MMMM d, yyyy") : "N/A";

            if (cert.ExpiryDate.HasValue)
            {
                int dayDiff = (cert.ExpiryDate.Value.Date - DateTime.Today).Days;
                if (dayDiff >= 0)
                {
                    isExpiringSoon = true;
                    TxtModalDurationPrefix.Text = "Expiring in ";
                    TxtModalOverdueDays.Text = $"{dayDiff} day{(dayDiff == 1 ? "" : "s")}";
                }
                else
                {
                    isExpiringSoon = false;
                    int overdueDays = Math.Abs(dayDiff);
                    TxtModalDurationPrefix.Text = "Overdue by ";
                    TxtModalOverdueDays.Text = $"{overdueDays} day{(overdueDays == 1 ? "" : "s")}";
                }
            }
            else
            {
                TxtModalDurationPrefix.Text = isExpiringSoon ? "Expiring in " : "Overdue by ";
                TxtModalOverdueDays.Text = "N/A";
            }

            ApplyModalVariantStyle(isExpiringSoon, cert.ExpiryDate);

            bool hasMultiple = _currentExpiredCerts.Count > 1;
            BtnPrevCert.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;
            BtnNextCert.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;

            BtnPrevCert.IsEnabled = _currentCertIndex > 0;
            BtnNextCert.IsEnabled = _currentCertIndex < _currentExpiredCerts.Count - 1;

            BtnPrevCert.Opacity = BtnPrevCert.IsEnabled ? 1.0 : 0.4;
            BtnNextCert.Opacity = BtnNextCert.IsEnabled ? 1.0 : 0.4;
        }

        private void ApplyModalVariantStyle(bool isExpiringSoon, DateTime? expiryDate)
        {
            if (isExpiringSoon)
            {
                var amberColor = (Color)ColorConverter.ConvertFromString("#805833");
                var warmTextBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#D49A6A"));

                TxtModalOverdueDays.Foreground = warmTextBrush;
                ModalWarningBox.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#241A10"));
                ModalWarningBox.BorderBrush = new SolidColorBrush(amberColor);
                TxtModalActionPrefix.Text = "Renewal Required before ";
                TxtModalActionShift.Text = expiryDate.HasValue ? $"{expiryDate.Value:MMM d, yyyy}." : "expiration date.";
                TxtModalActionShift.Foreground = warmTextBrush;

                BtnModalPrimaryAction.Background = new SolidColorBrush(amberColor);
                BtnModalPrimaryAction.Content = "Schedule Recertification";
            }
            else
            {
                var redAccent = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FB7185"));
                string shift = string.IsNullOrEmpty(_currentAlert?.AffectedShift) ? "Off (Wed)." : _currentAlert.AffectedShift;

                TxtModalOverdueDays.Foreground = redAccent;
                ModalWarningBox.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#28151B"));
                ModalWarningBox.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4A1822"));
                TxtModalActionPrefix.Text = "Action Required for ";
                TxtModalActionShift.Text = shift.EndsWith(".") ? shift : $"{shift}.";
                TxtModalActionShift.Foreground = redAccent;

                BtnModalPrimaryAction.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E05263"));
                BtnModalPrimaryAction.Content = "Nominate Replacement";
            }
        }

        private void BtnPrevCert_Click(object sender, RoutedEventArgs e)
        {
            if (_currentCertIndex > 0)
            {
                _currentCertIndex--;
                DisplayCurrentCertificate();
            }
        }

        private void BtnNextCert_Click(object sender, RoutedEventArgs e)
        {
            if (_currentCertIndex < _currentExpiredCerts.Count - 1)
            {
                _currentCertIndex++;
                DisplayCurrentCertificate();
            }
        }

        private void BtnCloseExpiredModal_Click(object sender, RoutedEventArgs e)
        {
            ExpiredModalOverlay.Visibility = Visibility.Collapsed;
        }

        private void ExpiredModalOverlay_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == ExpiredModalOverlay)
            {
                ExpiredModalOverlay.Visibility = Visibility.Collapsed;
            }
        }

        private void BtnNominateReplacement_Click(object sender, RoutedEventArgs e)
        {
            bool isExpiringSoon = _currentAlert?.Status.Contains("Expiring", StringComparison.OrdinalIgnoreCase) ?? false;
            ExpiredModalOverlay.Visibility = Visibility.Collapsed;

            if (isExpiringSoon)
            {
                RequestNavigateToForecast?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                // Existing replacement nomination workflow for EXPIRED mechanics
            }
        }

        #endregion
    }
}