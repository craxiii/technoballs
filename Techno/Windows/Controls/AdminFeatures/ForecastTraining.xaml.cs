using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        private ForecastItemModel? _selectedScheduleItem;
        private bool _isUpdatingModalInputs;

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

        private async void BtnTrainingCatalog_Click(object sender, RoutedEventArgs e)
        {
            await CatalogModal.OpenAsync();
        }

        private async void CatalogModal_CatalogUpdated(object? sender, EventArgs e)
        {
            await RefreshDashboardDataAsync();
        }

        #region Schedule Training Modal

        private async void BtnStatusBadge_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not ForecastItemModel item || !item.CanSchedule)
                return;

            _selectedScheduleItem = item;
            _isUpdatingModalInputs = true;

            try
            {
                int duration = Math.Max(1, item.DurationDays);
                TxtModalPersonName.Text = item.PersonName;
                TxtModalCertTitle.Text = item.CertTitle;
                TxtModalExpiryInfo.Text = $"Expires: {item.ExpiryDateText} ({item.DaysLeftText})";
                TxtModalDurationInfo.Text = $"{duration} day{(duration == 1 ? "" : "s")} (catalog)";

                DateTime defaultDate = item.TrainingDate.HasValue
                    ? item.TrainingDate.Value.Date
                    : DateTime.Today.AddDays(1);

                DpTrainingStartDate.SelectedDate = defaultDate;

                bool hasExistingBooking = item.RawStatus.Equals("Scheduled", StringComparison.OrdinalIgnoreCase)
                                       || item.RawStatus.Equals("Requested", StringComparison.OrdinalIgnoreCase);

                BtnUnscheduleTraining.Visibility = hasExistingBooking ? Visibility.Visible : Visibility.Collapsed;
                BtnConfirmSchedule.Content = hasExistingBooking ? "Update Schedule" : "Confirm & Book";
            }
            finally
            {
                _isUpdatingModalInputs = false;
            }

            ScheduleModalOverlay.Visibility = Visibility.Visible;
            await UpdateModalShiftImpactPreviewAsync();
        }

        private async void DpTrainingStartDate_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingModalInputs || _selectedScheduleItem == null) return;
            await UpdateModalShiftImpactPreviewAsync();
        }

        private async Task UpdateModalShiftImpactPreviewAsync()
        {
            if (_selectedScheduleItem == null || !DpTrainingStartDate.SelectedDate.HasValue)
            {
                TxtModalShiftImpactPreview.Text = "Select a training start date.";
                return;
            }

            try
            {
                DateTime start = DpTrainingStartDate.SelectedDate.Value.Date;
                int duration = Math.Max(1, _selectedScheduleItem.DurationDays);
                DateTime end = start.AddDays(duration - 1);

                int affected = await _db.CountMechanicWorkingShiftsInRangeAsync(_selectedScheduleItem.UserId, start, end);

                string rangeLabel = duration == 1 ? $"{start:d MMM}" : $"{start:d MMM} – {end:d MMM}";

                TxtModalShiftImpactPreview.Text = affected > 0
                    ? $"{affected} rostered working shift{(affected == 1 ? "" : "s")} ({rangeLabel}) will automatically switch to Training."
                    : $"No active working shifts fall on {rangeLabel}.";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Shift Preview Error]: {ex.Message}");
                TxtModalShiftImpactPreview.Text = "Training will be marked as Booked on the selected date.";
            }
        }

        private async void BtnConfirmSchedule_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedScheduleItem == null) return;

            if (!DpTrainingStartDate.SelectedDate.HasValue)
            {
                MessageBox.Show("Please select a training start date.", "Missing Date", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            DateTime startDate = DpTrainingStartDate.SelectedDate.Value.Date;
            int durationDays = Math.Max(1, _selectedScheduleItem.DurationDays);

            try
            {
                BtnConfirmSchedule.IsEnabled = false;
                await _db.ScheduleTrainingFromForecastAsync(
                    _selectedScheduleItem.UserId,
                    _selectedScheduleItem.QualificationId,
                    startDate,
                    durationDays);

                ScheduleModalOverlay.Visibility = Visibility.Collapsed;
                _selectedScheduleItem = null;

                await RefreshDashboardDataAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to schedule training: {ex.Message}", "Schedule Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnConfirmSchedule.IsEnabled = true;
            }
        }

        private async void BtnUnscheduleTraining_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedScheduleItem == null) return;

            try
            {
                BtnUnscheduleTraining.IsEnabled = false;
                await _db.ClearForecastTrainingAsync(
                    _selectedScheduleItem.UserId,
                    _selectedScheduleItem.QualificationId);

                ScheduleModalOverlay.Visibility = Visibility.Collapsed;
                _selectedScheduleItem = null;

                await RefreshDashboardDataAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to unschedule training: {ex.Message}", "Unschedule Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnUnscheduleTraining.IsEnabled = true;
            }
        }

        private void BtnCloseScheduleModal_Click(object sender, RoutedEventArgs e)
        {
            ScheduleModalOverlay.Visibility = Visibility.Collapsed;
            _selectedScheduleItem = null;
        }

        private void ScheduleModalOverlay_MouseDown(object sender, MouseButtonEventArgs e)
        {
            ScheduleModalOverlay.Visibility = Visibility.Collapsed;
            _selectedScheduleItem = null;
        }

        private void ScheduleModalCard_MouseDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
        }

        #endregion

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
                        string normalizedStatus = (item.Status ?? string.Empty).Trim().ToLowerInvariant();
                        bool isExplicitlyUnscheduled = string.IsNullOrEmpty(normalizedStatus)
                            || normalizedStatus == "not scheduled"
                            || normalizedStatus == "unscheduled";

                        bool isScheduled = !isExplicitlyUnscheduled && (
                            item.TrainingDate.HasValue
                            || normalizedStatus == "scheduled"
                            || normalizedStatus == "booked"
                            || normalizedStatus == "requested"
                            || normalizedStatus == "approved"
                            || normalizedStatus == "pending"
                            || normalizedStatus == "completed");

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
                        UserId = record.UserId,
                        QualificationId = record.QualificationId,
                        PersonName = record.PersonName,
                        CertTitle = record.CertTitle,
                        CertSubnote = record.CertSubnote,
                        ExpiryDateText = expiryDate.ToString("dd MMM yyyy"),
                        DaysLeftText = daysLeftText,
                        RosterImpactText = impactText,
                        RawStatus = record.StatusText,
                        TrainingDate = record.TrainingDate,
                        DurationDays = record.DurationDays,
                        CanSchedule = !isLicence,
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
            string normalized = (status ?? string.Empty).Trim().ToLowerInvariant();

            if (normalized == "scheduled" || normalized == "booked" || normalized == "approved")
            {
                string label = date.HasValue ? $"Booked {date.Value:d MMM}" : "Booked";
                return (label, new SolidColorBrush(Color.FromRgb(0x06, 0x4E, 0x3B)), new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99)));
            }

            if (normalized == "requested" || normalized == "pending")
            {
                string label = date.HasValue ? $"Requested {date.Value:d MMM}" : "Requested";
                return (label, new SolidColorBrush(Color.FromRgb(0x0C, 0x4A, 0x6E)), new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)));
            }

            if (normalized.Contains("renew") || isLicence)
            {
                return ("Renew with CAAP", new SolidColorBrush(Color.FromRgb(0x45, 0x30, 0x11)), new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)));
            }

            return ("Not scheduled", new SolidColorBrush(Color.FromRgb(0x3B, 0x1E, 0x22)), new SolidColorBrush(Color.FromRgb(0xFB, 0x71, 0x85)));
        }

        #endregion
    }

    public class ForecastItemModel
    {
        public int UserId { get; set; }
        public int QualificationId { get; set; }
        public string PersonName { get; set; } = string.Empty;
        public string CertTitle { get; set; } = string.Empty;
        public string CertSubnote { get; set; } = string.Empty;
        public string ExpiryDateText { get; set; } = string.Empty;
        public string DaysLeftText { get; set; } = string.Empty;
        public string RosterImpactText { get; set; } = string.Empty;
        public string RawStatus { get; set; } = "Not scheduled";
        public DateTime? TrainingDate { get; set; }
        public int DurationDays { get; set; } = 2;
        public bool CanSchedule { get; set; } = true;
        public string StatusBadgeText { get; set; } = string.Empty;
        public Brush BadgeBgBrush { get; set; } = Brushes.Transparent;
        public Brush BadgeFgBrush { get; set; } = Brushes.White;
    }
}