using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Techno.Models;
using Techno.Services;

namespace Techno.Windows.Controls.AdminFeatures
{
    public class RoleCoverageTooltipConverter : IMultiValueConverter
    {
        public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length < 3 ||
                values[1] is not DayCoverage day ||
                values[2] is not RosterPlanning planner ||
                parameter is not string shiftType)
            {
                return null;
            }

            int dayIdx = planner.WeekDays.IndexOf(day);
            if (dayIdx < 0 || dayIdx >= 7) return null;

            var counts = ShiftValidationEngine.GetRoleCountsForShift(planner.MechanicRows, dayIdx, shiftType);
            int total = counts.Values.Sum();

            var sb = new StringBuilder();
            sb.AppendLine($"{day.DayName} {day.DayNumber} • {shiftType.ToUpperInvariant()} ({total}/15)");
            sb.AppendLine("─────────────────────────────");

            string[] orderedRoles = { "IA", "EGR", "RTS", "MR", "MS", "NCS" };
            foreach (var role in orderedRoles)
            {
                int req = ShiftValidationEngine.RoleRequirements[role];
                int cur = counts.TryGetValue(role, out int c) ? c : 0;

                string status = cur == req
                    ? "✓"
                    : (cur < req ? $"⚠ Need {req - cur} more" : $"▲ Over +{cur - req}");

                sb.AppendLine($"{role,-4} {cur} / {req}   {status}");
            }

            return sb.ToString().TrimEnd();
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public class ReplacementCandidateOption
    {
        public MechanicRosterRow Row { get; set; } = null!;
        public string FullName => Row.FullName;
        public string PrimaryRole => Row.PrimaryRole;
        public int WeeklyWorkingShifts { get; set; }
        public string DisplayText => $"{FullName} ({PrimaryRole} • {WeeklyWorkingShifts} shifts this wk)";
        public override string ToString() => DisplayText;
    }

    public class ReplacementShiftSlot : INotifyPropertyChanged
    {
        private ReplacementCandidateOption? _selectedCandidate;
        private bool _isCovered;
        private string _coveredByText = string.Empty;

        public int DayIndex { get; set; }
        public DateTime Date { get; set; }
        public string DayLabel => Date.ToString("ddd, MMM d").ToUpperInvariant();
        public string ShiftType { get; set; } = string.Empty;
        public List<ReplacementCandidateOption> Candidates { get; set; } = new();

        public ReplacementCandidateOption? SelectedCandidate
        {
            get => _selectedCandidate;
            set
            {
                _selectedCandidate = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedCandidate)));
            }
        }

        public bool HasCandidates => Candidates.Count > 0;
        public bool ShowCandidateDropdown => IsNotCovered && HasCandidates;
        public bool ShowNoCandidatesLabel => IsNotCovered && !HasCandidates;

        public bool IsCovered
        {
            get => _isCovered;
            set
            {
                _isCovered = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCovered)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNotCovered)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowCandidateDropdown)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowNoCandidatesLabel)));
            }
        }

        public bool IsNotCovered => !IsCovered;

        public string CoveredByText
        {
            get => _coveredByText;
            set
            {
                _coveredByText = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CoveredByText)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public partial class RosterPlanning : UserControl, INotifyPropertyChanged
    {
        private readonly DatabaseService _db = new DatabaseService();
        private DateTime _currentWeekStart;
        private bool _isPopulatingGrid;
        private bool _isValidationQueued;
        private bool _hasUnsavedChanges;
        private bool _warningsExpanded;

        private readonly Dictionary<int, string> _amtLicenseByUserId = new();

        public ObservableCollection<MechanicRosterRow> MechanicRows { get; set; } = new();
        public ObservableCollection<QualificationAlert> QualificationAlerts { get; set; } = new();
        public ObservableCollection<DayCoverage> WeekDays { get; set; } = new();

        public event EventHandler? RequestNavigateToForecast;

        // Multi-Certificate Modal State
        private QualificationAlert? _currentAlert;
        private List<ExpiredCertDetail> _currentExpiredCerts = new();
        private int _currentCertIndex = 0;

        // Schedule Recertification Modal State
        private QualificationAlert? _recertTargetAlert;
        private string? _recertTargetCertCode;

        // Replacement Modal State
        private MechanicRosterRow? _replacementTargetRow;

        private Panel? _windowHostPanel;

        public string CurrentWeekRangeText => $"{_currentWeekStart:MMM d} - {_currentWeekStart.AddDays(6):MMM d}";

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public RosterPlanning()
        {
            InitializeComponent();
            DataContext = this;

            _currentWeekStart = GetMondayOfWeek(DateTime.Today);

            Unloaded += RosterPlanning_Unloaded;
            _ = LoadRosterDataAsync();
        }

        private static DateTime GetMondayOfWeek(DateTime date)
        {
            int diff = (7 + (date.DayOfWeek - DayOfWeek.Monday)) % 7;
            return date.AddDays(-1 * diff).Date;
        }

        private void SetUnsavedChanges(bool hasChanges)
        {
            _hasUnsavedChanges = hasChanges;
            if (UnsavedBadge != null)
            {
                UnsavedBadge.Visibility = hasChanges ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void RosterPlanning_Unloaded(object sender, RoutedEventArgs e)
        {
            RestoreModalOverlay(ExpiredModalOverlay);
            RestoreModalOverlay(ReplacementModalOverlay);
            RestoreModalOverlay(ScheduleRecertModalOverlay);
            RestoreModalOverlay(ResetModalOverlay);
            _windowHostPanel = null;
        }

        private void RestoreModalOverlay(Grid overlay)
        {
            if (_windowHostPanel != null && overlay.Parent == _windowHostPanel)
            {
                overlay.Visibility = Visibility.Collapsed;
                _windowHostPanel.Children.Remove(overlay);
                RosterRootGrid.Children.Add(overlay);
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

        private void PromoteModalOverlayToFullWindow(Grid overlay, int zIndex)
        {
            var rootPanel = FindOutermostWindowPanel();
            if (rootPanel != null && overlay.Parent != rootPanel)
            {
                if (overlay.Parent is Panel currentParent)
                {
                    currentParent.Children.Remove(overlay);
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

                overlay.Margin = marginOffset;
                overlay.HorizontalAlignment = HorizontalAlignment.Stretch;
                overlay.VerticalAlignment = VerticalAlignment.Stretch;

                if (rootPanel is Grid rootGrid)
                {
                    Grid.SetRow(overlay, 0);
                    Grid.SetColumn(overlay, 0);
                    Grid.SetRowSpan(overlay, Math.Max(1, rootGrid.RowDefinitions.Count));
                    Grid.SetColumnSpan(overlay, Math.Max(1, rootGrid.ColumnDefinitions.Count));
                }

                Panel.SetZIndex(overlay, zIndex);
                rootPanel.Children.Add(overlay);
                _windowHostPanel = rootPanel;
            }
        }

        public async Task LoadRosterDataAsync()
        {
            _isPopulatingGrid = true;
            MechanicRows.Clear();
            QualificationAlerts.Clear();
            _amtLicenseByUserId.Clear();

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
                var alertCertsMap = await _db.GetQualificationAlertCertsAsync();
                var mechanicRecords = await _db.GetRosterMechanicsAsync();
                var shiftMap = await _db.GetWeeklyShiftsAsync(_currentWeekStart, _currentWeekStart.AddDays(6));

                var tempRows = new List<MechanicRosterRow>();
                var unsortedAlerts = new List<(QualificationAlert Alert, bool IsExpiringSoon, int ExpiredCount, DateTime EarliestExpiry)>();

                foreach (var (row, amtLicense, affectedShift) in mechanicRecords)
                {
                    _amtLicenseByUserId[row.UserId] = amtLicense;

                    bool expired = ShiftValidationEngine.IsMechanicExpired(row);
                    bool expiringSoon = !expired && row.QualificationStatus.Contains("EXPIRING", StringComparison.OrdinalIgnoreCase);

                    if (expired)
                    {
                        row.IsCoreExpired = true;
                        row.QualificationStatus = "EXPIRED";
                    }
                    else if (expiringSoon)
                    {
                        row.QualificationStatus = "EXPIRING_SOON";
                    }

                    tempRows.Add(row);

                    if (expired || expiringSoon)
                    {
                        var allCerts = alertCertsMap.TryGetValue(row.UserId, out var certs) ? certs : new List<ExpiredCertDetail>();

                        var relevantCerts = expiringSoon
                            ? allCerts.Where(c => !c.ExpiryDate.HasValue || c.ExpiryDate.Value.Date >= DateTime.Today).ToList()
                            : allCerts.Where(c => c.ExpiryDate.HasValue && c.ExpiryDate.Value.Date < DateTime.Today).ToList();

                        if (relevantCerts.Count == 0)
                        {
                            relevantCerts = allCerts;
                        }

                        var firstCert = relevantCerts.FirstOrDefault();
                        int expiredCount = expiringSoon ? 0 : Math.Max(1, relevantCerts.Count);
                        DateTime earliestExpiry = relevantCerts
                            .Where(c => c.ExpiryDate.HasValue)
                            .Select(c => c.ExpiryDate!.Value)
                            .DefaultIfEmpty(DateTime.MaxValue)
                            .Min();

                        string badgeStatus = expiringSoon
                            ? "Expiring Soon"
                            : (expiredCount > 1 ? $"{expiredCount} EXPIRED" : "EXPIRED");

                        string weekAffectedShift = GetFirstActiveShiftLabelInWeek(row.UserId, shiftMap) ?? affectedShift;

                        var alert = new QualificationAlert
                        {
                            UserId = row.UserId,
                            FullName = row.FullName,
                            PrimaryRole = row.PrimaryRole,
                            Status = badgeStatus,
                            AmtLicense = amtLicense,
                            CertId = firstCert?.CertId ?? "L2_LINE_MAINT",
                            IssuedDate = firstCert?.IssuedDate,
                            ExpiryDate = firstCert?.ExpiryDate,
                            AffectedShift = weekAffectedShift,
                            ExpiredCertificates = relevantCerts
                        };

                        unsortedAlerts.Add((alert, expiringSoon, expiredCount, earliestExpiry));
                    }
                }

                var sortedAlerts = unsortedAlerts
                    .OrderBy(x => x.IsExpiringSoon ? 1 : 0)
                    .ThenByDescending(x => x.ExpiredCount)
                    .ThenBy(x => x.EarliestExpiry)
                    .Select(x => x.Alert);

                foreach (var alert in sortedAlerts)
                {
                    QualificationAlerts.Add(alert);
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
                            if (e.PropertyName == nameof(MechanicDayShift.SelectedShift) && !_isPopulatingGrid)
                            {
                                SetUnsavedChanges(true);
                                QueueValidationRefresh();
                            }
                        };
                    }
                    MechanicRows.Add(row);
                }

                TxtActivePersonnelBadge.Text = $"{MechanicRows.Count} Active Personnel";
                SetUnsavedChanges(false);
                RunValidation();
                ApplyFilters();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DB Load Error: {ex.Message}");
                RunValidation();
            }
            finally
            {
                _isPopulatingGrid = false;
            }
        }

        private void QueueValidationRefresh()
        {
            if (_isValidationQueued) return;
            _isValidationQueued = true;

            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                _isValidationQueued = false;
                RunValidation();
                ApplyFilters();
            }));
        }

        private string? GetFirstActiveShiftLabelInWeek(int userId, Dictionary<(int userId, DateTime date), string> shiftMap)
        {
            for (int i = 0; i < 7; i++)
            {
                DateTime d = _currentWeekStart.AddDays(i).Date;
                if (shiftMap.TryGetValue((userId, d), out var shift) &&
                    !shift.Equals("Off", StringComparison.OrdinalIgnoreCase) &&
                    !shift.Equals("Training", StringComparison.OrdinalIgnoreCase))
                {
                    return $"{shift} ({d:ddd, MMM d})";
                }
            }
            return null;
        }

        private string? GetLiveActiveShiftLabelForRow(MechanicRosterRow row)
        {
            for (int i = 0; i < 7; i++)
            {
                string shift = row.Days[i].SelectedShift;
                if (!string.IsNullOrWhiteSpace(shift) &&
                    !shift.Equals("Off", StringComparison.OrdinalIgnoreCase) &&
                    !shift.Equals("Training", StringComparison.OrdinalIgnoreCase))
                {
                    DateTime d = _currentWeekStart.AddDays(i);
                    return $"{shift} ({d:ddd, MMM d})";
                }
            }
            return null;
        }

        private async void BtnPublishRoster_Click(object sender, RoutedEventArgs e)
        {
            BtnPublishRoster.IsEnabled = false;
            try
            {
                await _db.PublishWeeklyRosterAsync(MechanicRows, _currentWeekStart);
                SetUnsavedChanges(false);
                MessageBox.Show(
                    $"Roster for {CurrentWeekRangeText} published and saved successfully!",
                    "Roster Published",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to publish roster: {ex.Message}", "Database Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnPublishRoster.IsEnabled = true;
            }
        }

        private async void BtnCopyPrevWeek_Click(object sender, RoutedEventArgs e)
        {
            DateTime prevStart = _currentWeekStart.AddDays(-7);
            DateTime prevEnd = prevStart.AddDays(6);

            var confirm = MessageBox.Show(
                $"Copy shift assignments from {prevStart:MMM d} - {prevEnd:MMM d} into {CurrentWeekRangeText}?\n\n" +
                "• Approved 'Training' blocks in this week will be preserved.\n" +
                "• Mechanics with EXPIRED qualifications will remain Off.",
                "Copy Previous Week",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            BtnCopyPrevWeek.IsEnabled = false;
            try
            {
                var prevShiftMap = await _db.GetWeeklyShiftsAsync(prevStart, prevEnd);
                if (prevShiftMap.Count == 0)
                {
                    MessageBox.Show("No saved shifts were found for the previous week.", "Nothing to Copy", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                _isPopulatingGrid = true;
                int copiedCells = 0;

                foreach (var row in MechanicRows)
                {
                    bool expired = ShiftValidationEngine.IsMechanicExpired(row);

                    for (int i = 0; i < 7; i++)
                    {
                        if (row.Days[i].SelectedShift.Equals("Training", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (expired)
                        {
                            row.Days[i].SelectedShift = "Off";
                            continue;
                        }

                        DateTime prevDate = prevStart.AddDays(i).Date;
                        string sourceShift = prevShiftMap.TryGetValue((row.UserId, prevDate), out var s) ? s : "Off";
                        if (sourceShift.Equals("Training", StringComparison.OrdinalIgnoreCase))
                        {
                            sourceShift = "Off";
                        }

                        if (!row.Days[i].SelectedShift.Equals(sourceShift, StringComparison.OrdinalIgnoreCase))
                        {
                            row.Days[i].SelectedShift = sourceShift;
                            copiedCells++;
                        }
                    }
                }

                _isPopulatingGrid = false;
                if (copiedCells > 0)
                {
                    SetUnsavedChanges(true);
                }

                RunValidation();
                ApplyFilters();
            }
            catch (Exception ex)
            {
                _isPopulatingGrid = false;
                MessageBox.Show($"Failed to copy previous week: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnCopyPrevWeek.IsEnabled = true;
            }
        }

        private void BtnAutoFillSlots_Click(object sender, RoutedEventArgs e)
        {
            if (MechanicRows.Count == 0) return;

            var confirm = MessageBox.Show(
                $"Automatically fill open shift slots for {CurrentWeekRangeText}?\n\n" +
                "• Keeps all existing shifts and approved 'Training' blocks.\n" +
                "• Skips technicians with EXPIRED qualifications.\n" +
                "• Prevents Night → Morning turnarounds and limits streaks to 5 days.\n" +
                "• Balances total weekly shifts across eligible staff.",
                "Auto-Fill Open Slots",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            _isPopulatingGrid = true;
            int filledCount;
            try
            {
                filledCount = ShiftValidationEngine.AutoFillOpenSlots(MechanicRows.ToList());
            }
            finally
            {
                _isPopulatingGrid = false;
            }

            if (filledCount > 0)
            {
                SetUnsavedChanges(true);
            }

            RunValidation();
            ApplyFilters();

            int compliantShifts = WeekDays.Count(d => d.IsMorningCompliant)
                                + WeekDays.Count(d => d.IsAfternoonCompliant)
                                + WeekDays.Count(d => d.IsNightCompliant);

            string summary = filledCount == 0
                ? "No additional open slots could be filled with the currently eligible workforce and rest limits."
                : $"Assigned {filledCount} open shift slot{(filledCount == 1 ? "" : "s")}.\n\n" +
                  $"Fully staffed shifts this week: {compliantShifts} / 21.\n" +
                  "Review the grid and click 'Publish roster' when ready.";

            MessageBox.Show(summary, "Auto-Fill Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        #region Two-Mode Reset Modal (Triggered by Sidebar Refresh/Reset Button)

        public void OpenResetModal()
        {
            TxtResetWeekSubtitle.Text = $"Week of {CurrentWeekRangeText}";
            BtnRevertUnsaved.IsEnabled = _hasUnsavedChanges;
            TxtRevertStatusHint.Text = _hasUnsavedChanges
                ? "Discards your current edits and reloads the last published schedule from the database."
                : "No unsaved changes detected — grid already matches the saved database schedule.";

            PromoteModalOverlayToFullWindow(ResetModalOverlay, 10001);
            ResetModalOverlay.Visibility = Visibility.Visible;
        }

        private async void BtnRevertUnsaved_Click(object sender, RoutedEventArgs e)
        {
            ResetModalOverlay.Visibility = Visibility.Collapsed;
            await LoadRosterDataAsync();
        }

        private void BtnClearWeekToOff_Click(object sender, RoutedEventArgs e)
        {
            ResetModalOverlay.Visibility = Visibility.Collapsed;

            _isPopulatingGrid = true;
            int clearedCells = 0;

            try
            {
                foreach (var row in MechanicRows)
                {
                    for (int i = 0; i < 7; i++)
                    {
                        string current = row.Days[i].SelectedShift;
                        if (current.Equals("Training", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (!current.Equals("Off", StringComparison.OrdinalIgnoreCase))
                        {
                            row.Days[i].SelectedShift = "Off";
                            clearedCells++;
                        }
                    }
                }
            }
            finally
            {
                _isPopulatingGrid = false;
            }

            if (clearedCells > 0)
            {
                SetUnsavedChanges(true);
            }

            RunValidation();
            ApplyFilters();
        }

        private void BtnCloseResetModal_Click(object sender, RoutedEventArgs e)
        {
            ResetModalOverlay.Visibility = Visibility.Collapsed;
        }

        private void ResetModalOverlay_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == ResetModalOverlay)
            {
                ResetModalOverlay.Visibility = Visibility.Collapsed;
            }
        }

        #endregion

        private void RunValidation()
        {
            ShiftValidationEngine.EvaluateWeeklyCoverage(
                MechanicRows.ToList(),
                WeekDays,
                out List<string> ruleWarnings);

            if (ruleWarnings.Count == 0)
            {
                ValidationBannerBorder.Visibility = Visibility.Collapsed;
            }
            else
            {
                ValidationBannerBorder.Visibility = Visibility.Visible;
                TxtValidationSummary.Text = $"{ruleWarnings.Count} roster compliance warning{(ruleWarnings.Count == 1 ? "" : "s")} detected for {CurrentWeekRangeText}";
                IcRuleWarnings.ItemsSource = ruleWarnings;
            }
        }

        private void BtnToggleWarnings_Click(object sender, RoutedEventArgs e)
        {
            _warningsExpanded = !_warningsExpanded;
            IcRuleWarnings.Visibility = _warningsExpanded ? Visibility.Visible : Visibility.Collapsed;
            BtnToggleWarnings.Content = _warningsExpanded ? "Hide Details" : "Show Details";
        }

        #region Search & Filter Chips

        private void FilterChip_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            ApplyFilters();
        }

        private void TxtSearchMechanic_TextChanged(object sender, TextChangedEventArgs e)
        {
            bool hasText = !string.IsNullOrWhiteSpace(TxtSearchMechanic.Text);
            TxtSearchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            BtnClearSearch.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
            ApplyFilters();
        }

        private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
        {
            TxtSearchMechanic.Text = string.Empty;
        }

        private void ApplyFilters()
        {
            ICollectionView view = CollectionViewSource.GetDefaultView(MechanicRows);
            if (view == null) return;

            string query = (TxtSearchMechanic?.Text ?? string.Empty).Trim();

            view.Filter = obj =>
            {
                if (obj is not MechanicRosterRow row) return false;

                if (RbFilterRTS?.IsChecked == true && !row.PrimaryRole.Equals("RTS", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (RbFilterIA?.IsChecked == true && !row.PrimaryRole.Equals("IA", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (RbFilterEGR?.IsChecked == true && !row.PrimaryRole.Equals("EGR", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (RbFilterMR?.IsChecked == true && !row.PrimaryRole.Equals("MR", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (RbFilterMS?.IsChecked == true && !row.PrimaryRole.Equals("MS", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (RbFilterNCS?.IsChecked == true && !row.PrimaryRole.Equals("NCS", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (RbFilterAlerts?.IsChecked == true && row.QualificationStatus.Equals("VALID", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (RbFilterTraining?.IsChecked == true && !row.Days.Any(d => d.SelectedShift.Equals("Training", StringComparison.OrdinalIgnoreCase)))
                    return false;

                if (!string.IsNullOrEmpty(query))
                {
                    bool nameMatch = row.FullName.Contains(query, StringComparison.OrdinalIgnoreCase);
                    bool licenseMatch = _amtLicenseByUserId.TryGetValue(row.UserId, out var lic) &&
                                        lic.Contains(query, StringComparison.OrdinalIgnoreCase);
                    if (!nameMatch && !licenseMatch) return false;
                }

                return true;
            };

            view.Refresh();

            int visibleCount = view.Cast<object>().Count();
            TxtGridSectionHeader.Text = visibleCount == MechanicRows.Count
                ? $"MANUAL SHIFT ASSIGNMENT ({MechanicRows.Count} MECHANICS)"
                : $"MANUAL SHIFT ASSIGNMENT ({visibleCount} OF {MechanicRows.Count} MECHANICS)";
        }

        #endregion

        #region Week Navigation

        private bool ConfirmDiscardUnsavedIfNeeded()
        {
            if (!_hasUnsavedChanges) return true;

            var res = MessageBox.Show(
                "You have unpublished shift changes for this week. Discard changes and switch weeks?",
                "Unsaved Roster Changes",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            return res == MessageBoxResult.Yes;
        }

        private async void BtnPrevWeek_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscardUnsavedIfNeeded()) return;
            _currentWeekStart = _currentWeekStart.AddDays(-7);
            await LoadRosterDataAsync();
        }

        private async void BtnNextWeek_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscardUnsavedIfNeeded()) return;
            _currentWeekStart = _currentWeekStart.AddDays(7);
            await LoadRosterDataAsync();
        }

        private async void BtnTodayWeek_Click(object sender, RoutedEventArgs e)
        {
            DateTime thisMonday = GetMondayOfWeek(DateTime.Today);
            if (_currentWeekStart == thisMonday) return;
            if (!ConfirmDiscardUnsavedIfNeeded()) return;

            _currentWeekStart = thisMonday;
            await LoadRosterDataAsync();
        }

        #endregion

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
            TxtModalMechanicName.Text = string.IsNullOrEmpty(alert.FullName) ? "Technician" : alert.FullName;
            TxtModalRole.Text = string.IsNullOrEmpty(alert.PrimaryRole) ? "AMT" : alert.PrimaryRole;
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

            PromoteModalOverlayToFullWindow(ExpiredModalOverlay, 9999);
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
                var liveRow = _currentAlert != null ? MechanicRows.FirstOrDefault(r => r.UserId == _currentAlert.UserId) : null;
                string? liveShift = liveRow != null ? GetLiveActiveShiftLabelForRow(liveRow) : null;
                string shiftDisplay = liveShift ?? "No active shifts this week.";

                TxtModalOverdueDays.Foreground = redAccent;
                ModalWarningBox.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#28151B"));
                ModalWarningBox.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4A1822"));
                TxtModalActionPrefix.Text = "Action Required for ";
                TxtModalActionShift.Text = shiftDisplay.EndsWith(".") ? shiftDisplay : $"{shiftDisplay}.";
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

        private async void BtnNominateReplacement_Click(object sender, RoutedEventArgs e)
        {
            if (_currentAlert == null) return;

            bool isExpiringSoon = _currentAlert.Status.Contains("Expiring", StringComparison.OrdinalIgnoreCase);
            var alertSnapshot = _currentAlert;
            ExpiredModalOverlay.Visibility = Visibility.Collapsed;

            if (isExpiringSoon)
            {
                OpenScheduleRecertModal(alertSnapshot);
                return;
            }

            await OpenReplacementModalAsync(alertSnapshot);
        }

        #endregion

        #region Schedule Recertification Modal

        private void OpenScheduleRecertModal(QualificationAlert alert)
        {
            _recertTargetAlert = alert;

            var currentCert = (_currentExpiredCerts.Count > 0 && _currentCertIndex < _currentExpiredCerts.Count)
                ? _currentExpiredCerts[_currentCertIndex]
                : alert.ExpiredCertificates.FirstOrDefault();

            _recertTargetCertCode = currentCert?.CertId ?? alert.CertId;

            TxtRecertMechanicName.Text = alert.FullName;
            TxtRecertMeta.Text = $"{alert.PrimaryRole} • {alert.AmtLicense}";
            TxtRecertCertCode.Text = string.IsNullOrWhiteSpace(_recertTargetCertCode) ? "N/A" : _recertTargetCertCode;

            DateTime? expiry = currentCert?.ExpiryDate ?? alert.ExpiryDate;
            TxtRecertExpiry.Text = expiry.HasValue ? expiry.Value.ToString("MMM d, yyyy") : "N/A";

            DpRecertStartDate.SelectedDate = DateTime.Today.AddDays(1);
            CboRecertDuration.SelectedValue = "2";

            PromoteModalOverlayToFullWindow(ScheduleRecertModalOverlay, 10002);
            ScheduleRecertModalOverlay.Visibility = Visibility.Visible;
        }

        private async void BtnConfirmScheduleRecert_Click(object sender, RoutedEventArgs e)
        {
            if (_recertTargetAlert == null) return;

            if (!DpRecertStartDate.SelectedDate.HasValue)
            {
                MessageBox.Show("Please select a training start date.", "Date Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            DateTime startDate = DpRecertStartDate.SelectedDate.Value.Date;
            int durationDays = int.TryParse(CboRecertDuration.SelectedValue?.ToString(), out int d) ? d : 2;

            BtnConfirmScheduleRecert.IsEnabled = false;
            try
            {
                var (affectedShifts, resolvedCode) = await _db.BookRecertificationTrainingAsync(
                    _recertTargetAlert.UserId,
                    _recertTargetCertCode,
                    startDate,
                    durationDays);

                // Sync current roster week grid cells if the booked training overlaps the visible week
                var row = MechanicRows.FirstOrDefault(r => r.UserId == _recertTargetAlert.UserId);
                if (row != null)
                {
                    _isPopulatingGrid = true;
                    try
                    {
                        DateTime endDate = startDate.AddDays(Math.Max(1, durationDays) - 1);
                        for (int i = 0; i < 7; i++)
                        {
                            DateTime dayDate = _currentWeekStart.AddDays(i).Date;
                            if (dayDate >= startDate && dayDate <= endDate &&
                                !row.Days[i].SelectedShift.Equals("Off", StringComparison.OrdinalIgnoreCase))
                            {
                                row.Days[i].SelectedShift = "Training";
                            }
                        }
                    }
                    finally
                    {
                        _isPopulatingGrid = false;
                    }

                    RunValidation();
                    ApplyFilters();
                }

                ScheduleRecertModalOverlay.Visibility = Visibility.Collapsed;

                var navChoice = MessageBox.Show(
                    $"Recertification training ({resolvedCode}) booked for {_recertTargetAlert.FullName} starting {startDate:MMM d, yyyy} ({durationDays} day{(durationDays == 1 ? "" : "s")}).\n" +
                    $"{affectedShifts} rostered shift{(affectedShifts == 1 ? "" : "s")} updated to Training.\n\n" +
                    "Open Forecast & Training to review?",
                    "Recertification Booked",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);

                if (navChoice == MessageBoxResult.Yes)
                {
                    RequestNavigateToForecast?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to schedule recertification: {ex.Message}", "Booking Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnConfirmScheduleRecert.IsEnabled = true;
            }
        }

        private void BtnCloseScheduleRecert_Click(object sender, RoutedEventArgs e)
        {
            ScheduleRecertModalOverlay.Visibility = Visibility.Collapsed;
            _recertTargetAlert = null;
        }

        private void ScheduleRecertOverlay_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == ScheduleRecertModalOverlay)
            {
                ScheduleRecertModalOverlay.Visibility = Visibility.Collapsed;
                _recertTargetAlert = null;
            }
        }

        #endregion

        #region Nominate Replacement Modal (Strictly Qualified NCS Staff)

        private async Task OpenReplacementModalAsync(QualificationAlert alert)
        {
            _replacementTargetRow = MechanicRows.FirstOrDefault(r => r.UserId == alert.UserId);
            if (_replacementTargetRow == null) return;

            TxtRepTargetName.Text = _replacementTargetRow.FullName;
            TxtRepTargetMeta.Text = $"{_replacementTargetRow.PrimaryRole} • {alert.AmtLicense} • Week of {CurrentWeekRangeText}";

            await PopulateReplacementSlotsAsync();

            PromoteModalOverlayToFullWindow(ReplacementModalOverlay, 10000);
            ReplacementModalOverlay.Visibility = Visibility.Visible;
        }

        private async Task PopulateReplacementSlotsAsync()
        {
            if (_replacementTargetRow == null) return;

            var slots = new List<ReplacementShiftSlot>();

            for (int i = 0; i < 7; i++)
            {
                string shift = _replacementTargetRow.Days[i].SelectedShift;
                if (string.IsNullOrWhiteSpace(shift) ||
                    shift.Equals("Off", StringComparison.OrdinalIgnoreCase) ||
                    shift.Equals("Training", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                DateTime slotDate = _currentWeekStart.AddDays(i).Date;

                // Query DB role_requirements to ensure NCS candidates hold every required certificate for the target role
                HashSet<int> qualifiedNcsIds = await _db.GetQualifiedNcsReplacementUserIdsAsync(
                    _replacementTargetRow.PrimaryRole,
                    slotDate);

                var candidates = MechanicRows
                    .Where(m => m.UserId != _replacementTargetRow.UserId
                             && qualifiedNcsIds.Contains(m.UserId)
                             && !ShiftValidationEngine.IsMechanicExpired(m)
                             && m.Days[i].SelectedShift.Equals("Off", StringComparison.OrdinalIgnoreCase)
                             && ShiftValidationEngine.CanAssignWithoutFatigue(m, i, shift))
                    .Select(m => new ReplacementCandidateOption
                    {
                        Row = m,
                        WeeklyWorkingShifts = m.Days.Count(d => !d.SelectedShift.Equals("Off", StringComparison.OrdinalIgnoreCase))
                    })
                    .OrderBy(c => c.WeeklyWorkingShifts)
                    .ThenBy(c => c.FullName)
                    .ToList();

                slots.Add(new ReplacementShiftSlot
                {
                    DayIndex = i,
                    Date = slotDate,
                    ShiftType = shift,
                    Candidates = candidates,
                    SelectedCandidate = candidates.FirstOrDefault()
                });
            }

            IcExpiredShiftsToCover.ItemsSource = slots;
            EmptyReplacementShiftsBox.Visibility = slots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BtnAssignReplacementSlot_Click(object sender, RoutedEventArgs e)
        {
            if (_replacementTargetRow == null || sender is not Button btn || btn.Tag is not ReplacementShiftSlot slot)
                return;

            var chosen = slot.SelectedCandidate;
            if (chosen == null)
            {
                MessageBox.Show("Select a qualified NCS replacement technician first.", "Selection Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            chosen.Row.Days[slot.DayIndex].SelectedShift = slot.ShiftType;
            _replacementTargetRow.Days[slot.DayIndex].SelectedShift = "Off";

            slot.IsCovered = true;
            slot.CoveredByText = $"✓ Reassigned to {chosen.FullName} ({chosen.PrimaryRole})";

            SetUnsavedChanges(true);
            QueueValidationRefresh();
        }

        private void BtnCloseReplacementModal_Click(object sender, RoutedEventArgs e)
        {
            ReplacementModalOverlay.Visibility = Visibility.Collapsed;
            _replacementTargetRow = null;
        }

        private void ReplacementOverlay_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == ReplacementModalOverlay)
            {
                ReplacementModalOverlay.Visibility = Visibility.Collapsed;
                _replacementTargetRow = null;
            }
        }

        #endregion
    }
}