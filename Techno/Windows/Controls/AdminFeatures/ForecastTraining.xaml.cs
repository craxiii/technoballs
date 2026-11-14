using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Techno.Services;

namespace Techno.Windows.Controls.AdminFeatures
{
    public partial class ForecastTraining : UserControl, INotifyPropertyChanged
    {
        private readonly DatabaseService _db = new DatabaseService();
        private int _selectedHorizonDays = 30;
        private bool _isRefreshing;
        private string _pendingApprovalsCount = "0";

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

            Loaded += async (s, e) => await RefreshDashboardDataAsync();
            _ = RefreshDashboardDataAsync();
        }

        public async Task RefreshDashboardDataAsync()
        {
            if (_isRefreshing) return;
            _isRefreshing = true;

            try
            {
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

        #region UI Formatting & Day-Bucket Calculations

        private static bool IsLicenceItem(string title) =>
            title.Contains("licence", StringComparison.OrdinalIgnoreCase)
            || title.Contains("license", StringComparison.OrdinalIgnoreCase)
            || title.Contains("caap", StringComparison.OrdinalIgnoreCase);

        private Brush GetSubTextBrush() =>
            TryFindResource("SubTextBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

        private async Task LoadHeaderAndApprovalsAsync()
        {
            try
            {
                var (shiftStartDate, pendingCount) = await _db.GetForecastHeaderDataAsync();

                if (shiftStartDate.HasValue)
                {
                    TxtShiftContext.Text = $"Shift B MNL from {shiftStartDate.Value:d MMM yyyy}";
                }

                PendingApprovalsCount = pendingCount.ToString();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Header/Approvals Load Error]: {ex.Message}");
            }
        }

        private async Task LoadKpiSummariesAsync()
        {
            try
            {
                var rawItems = await _db.GetForecastKpiRawDataAsync();

                DateTime currentDate = DateTime.Today;
                int count30 = 0;
                int countExpired = 0;
                int countScheduled = 0;
                int countUnscheduled = 0;
                var people30 = new HashSet<int>();
                var peopleExpired = new HashSet<int>();

                foreach (var item in rawItems)
                {
                    if (IsLicenceItem(item.Title)) continue;

                    int daysLeft = (item.ExpiryDate.Date - currentDate).Days;

                    if (daysLeft < 0)
                    {
                        countExpired++;
                        peopleExpired.Add(item.UserId);
                    }
                    else if (daysLeft <= 30)
                    {
                        count30++;
                        people30.Add(item.UserId);
                    }

                    if (daysLeft <= 30)
                    {
                        string normalizedStatus = item.Status.Trim().ToLowerInvariant();
                        bool isScheduled = item.TrainingDate.HasValue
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
                System.Diagnostics.Debug.WriteLine($"[KPI Load Error]: {ex.Message}");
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
                var rawRecords = await _db.GetForecastRawItemsAsync();

                DateTime currentDate = DateTime.Today;
                int totalCount = 0;
                var userFirstImpactMap = new Dictionary<int, int>();

                foreach (var record in rawRecords)
                {
                    DateTime expiryDate = record.ExpiryDate.Date;

                    int daysLeft = (expiryDate - currentDate).Days;
                    if (daysLeft > horizonDays) continue;

                    totalCount++;
                    DateTime effectiveStart = expiryDate < currentDate ? currentDate : expiryDate;
                    string impactText;

                    if (userFirstImpactMap.TryGetValue(record.UserId, out int earlierImpact) && earlierImpact > 0)
                    {
                        impactText = $"Within the {earlierImpact} shift{(earlierImpact > 1 ? "s" : "")} above";
                    }
                    else
                    {
                        userFirstImpactMap[record.UserId] = record.ShiftImpact;
                        impactText = record.ShiftImpact > 0
                            ? $"{record.ShiftImpact} shift{(record.ShiftImpact > 1 ? "s" : "")} from {effectiveStart:d MMM}"
                            : "Roster not uploaded";
                    }

                    string daysLeftText = daysLeft < 0
                        ? $"{Math.Abs(daysLeft)}d overdue"
                        : daysLeft == 0
                            ? "Today"
                            : $"{daysLeft} day{(daysLeft == 1 ? "" : "s")}";

                    bool isLicence = IsLicenceItem(record.CertTitle);
                    var (badgeText, bgBrush, fgBrush) = FormatStatusBadge(record.StatusText, record.TrainingDate, isLicence);

                    ForecastItems.Add(new ForecastItemModel
                    {
                        PersonName = record.PersonName,
                        CertTitle = record.CertTitle,
                        CertSubnote = record.CertSubnote,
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
                System.Diagnostics.Debug.WriteLine($"[Forecast Load Error]: {ex.Message}");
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