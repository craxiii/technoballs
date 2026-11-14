using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Techno.Models;
using Techno.Services;

namespace Techno.Windows.Controls.GuestFeatures
{
    public partial class Schedule : UserControl, INotifyPropertyChanged
    {
        private readonly DatabaseService _db = new DatabaseService();
        private UserProfile? _currentUser;
        private DateTime _currentWeekStart;
        private DateTime _currentMonthStart;
        private bool _isMonthlyView;
        private int _calendarRowCount = 5;

        public ObservableCollection<MechanicShiftItem> WeeklyShifts { get; set; } = new();
        public ObservableCollection<MechanicShiftItem> MonthlyShifts { get; set; } = new();

        public int CalendarRowCount
        {
            get => _calendarRowCount;
            set
            {
                if (_calendarRowCount != value)
                {
                    _calendarRowCount = value;
                    OnPropertyChanged(nameof(CalendarRowCount));
                }
            }
        }

        public string CurrentPeriodRangeText
        {
            get
            {
                if (_isMonthlyView)
                    return _currentMonthStart.ToString("MMMM yyyy");

                DateTime weekEnd = _currentWeekStart.AddDays(6);
                return _currentWeekStart.Year == weekEnd.Year
                    ? $"{_currentWeekStart:MMM d} - {weekEnd:MMM d, yyyy}"
                    : $"{_currentWeekStart:MMM d, yyyy} - {weekEnd:MMM d, yyyy}";
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public Schedule()
        {
            InitializeComponent();
            DataContext = this;

            int diffToMonday = ((int)DateTime.Today.DayOfWeek + 6) % 7;
            _currentWeekStart = DateTime.Today.AddDays(-diffToMonday);
            _currentMonthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        }

        public Schedule(UserProfile user) : this()
        {
            InitializeUser(user);
        }

        public void InitializeUser(UserProfile user)
        {
            _currentUser = user;
            if (!string.IsNullOrWhiteSpace(user.Name))
            {
                TxtMechanicSubtitle.Text = $"Published schedule for {user.Name} ({user.Position})";
            }

            _ = LoadScheduleAsync();
        }

        public async Task LoadScheduleAsync()
        {
            OnPropertyChanged(nameof(CurrentPeriodRangeText));

            if (_currentUser == null) return;

            try
            {
                if (_isMonthlyView)
                {
                    await LoadMonthlyScheduleAsync();
                }
                else
                {
                    await LoadWeeklyScheduleAsync();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Schedule Load Error]: {ex.Message}");
            }
        }

        private async Task LoadWeeklyScheduleAsync()
        {
            if (_currentUser == null) return;

            DateTime weekEnd = _currentWeekStart.AddDays(6);
            var shiftMap = await _db.GetMechanicWeeklyScheduleAsync(_currentUser.Id, _currentWeekStart, weekEnd);

            var items = new ObservableCollection<MechanicShiftItem>();
            for (int i = 0; i < 7; i++)
            {
                DateTime date = _currentWeekStart.AddDays(i).Date;
                string shift = shiftMap.TryGetValue(date, out var s) ? s : "Off";

                items.Add(new MechanicShiftItem
                {
                    WorkDate = date,
                    ShiftType = shift,
                    IsCurrentMonth = true
                });
            }

            WeeklyShifts = items;
            OnPropertyChanged(nameof(WeeklyShifts));

            UpdateSummaryCards(items, isMonthly: false);
        }

        private async Task LoadMonthlyScheduleAsync()
        {
            if (_currentUser == null) return;

            int diffToMonday = ((int)_currentMonthStart.DayOfWeek + 6) % 7;
            DateTime gridStart = _currentMonthStart.AddDays(-diffToMonday);

            DateTime lastDayOfMonth = _currentMonthStart.AddMonths(1).AddDays(-1);
            int totalDaysInGrid = (int)(lastDayOfMonth - gridStart).TotalDays + 1;
            int rows = (int)Math.Ceiling(totalDaysInGrid / 7.0);
            int totalCells = rows * 7;

            CalendarRowCount = rows;
            DateTime gridEnd = gridStart.AddDays(totalCells - 1);

            var shiftMap = await _db.GetMechanicWeeklyScheduleAsync(_currentUser.Id, gridStart, gridEnd);

            var items = new ObservableCollection<MechanicShiftItem>();
            for (int i = 0; i < totalCells; i++)
            {
                DateTime date = gridStart.AddDays(i).Date;
                string shift = shiftMap.TryGetValue(date, out var s) ? s : "Off";

                items.Add(new MechanicShiftItem
                {
                    WorkDate = date,
                    ShiftType = shift,
                    IsCurrentMonth = date.Month == _currentMonthStart.Month
                });
            }

            MonthlyShifts = items;
            OnPropertyChanged(nameof(MonthlyShifts));

            var activeMonthItems = items.Where(x => x.IsCurrentMonth).ToList();
            UpdateSummaryCards(activeMonthItems, isMonthly: true);
        }

        private void UpdateSummaryCards(IReadOnlyCollection<MechanicShiftItem> items, bool isMonthly)
        {
            int totalDays = items.Count;
            int workingDays = items.Count(x => x.IsWorkingShift);
            int restDays = totalDays - workingDays;

            TxtWorkingDaysCount.Text = $"{workingDays} {(workingDays == 1 ? "Day" : "Days")}";
            TxtRestDaysCount.Text = $"{restDays} {(restDays == 1 ? "Day" : "Days")}";

            TxtWorkingDaysSub.Text = isMonthly ? "Active duty days this month" : "Active duty days this week";
            TxtRestDaysSub.Text = isMonthly ? "Scheduled off-duty days this month" : "Scheduled off-duty days";

            var primary = items
                .Where(x => x.IsWorkingShift)
                .GroupBy(x => x.ShiftType)
                .OrderByDescending(g => g.Count())
                .FirstOrDefault();

            if (primary != null)
            {
                TxtPrimaryShift.Text = primary.Key;
                TxtPrimaryShiftHours.Text = primary.First().ShiftHours;
            }
            else
            {
                TxtPrimaryShift.Text = "Off";
                TxtPrimaryShiftHours.Text = "No active shifts assigned";
            }
        }

        private async void BtnWeeklyView_Click(object sender, RoutedEventArgs e)
        {
            if (!_isMonthlyView) return;

            _isMonthlyView = false;
            BtnWeeklyView.Tag = "Active";
            BtnMonthlyView.Tag = null;

            TxtScheduleTitle.Text = "My Weekly Schedule";
            WeeklyBoardGrid.Visibility = Visibility.Visible;
            MonthlyBoardGrid.Visibility = Visibility.Collapsed;

            // If current week isn't inside the selected month, jump to the first week of that month
            if (_currentWeekStart.Month != _currentMonthStart.Month || _currentWeekStart.Year != _currentMonthStart.Year)
            {
                int diffToMonday = ((int)_currentMonthStart.DayOfWeek + 6) % 7;
                _currentWeekStart = _currentMonthStart.AddDays(-diffToMonday);
            }

            await LoadScheduleAsync();
        }

        private async void BtnMonthlyView_Click(object sender, RoutedEventArgs e)
        {
            if (_isMonthlyView) return;

            _isMonthlyView = true;
            BtnMonthlyView.Tag = "Active";
            BtnWeeklyView.Tag = null;

            TxtScheduleTitle.Text = "My Monthly Schedule";
            WeeklyBoardGrid.Visibility = Visibility.Collapsed;
            MonthlyBoardGrid.Visibility = Visibility.Visible;

            // Sync month to the currently viewed week
            _currentMonthStart = new DateTime(_currentWeekStart.Year, _currentWeekStart.Month, 1);

            await LoadScheduleAsync();
        }

        private async void BtnPrevPeriod_Click(object sender, RoutedEventArgs e)
        {
            if (_isMonthlyView)
            {
                _currentMonthStart = _currentMonthStart.AddMonths(-1);
            }
            else
            {
                _currentWeekStart = _currentWeekStart.AddDays(-7);
            }

            await LoadScheduleAsync();
        }

        private async void BtnNextPeriod_Click(object sender, RoutedEventArgs e)
        {
            if (_isMonthlyView)
            {
                _currentMonthStart = _currentMonthStart.AddMonths(1);
            }
            else
            {
                _currentWeekStart = _currentWeekStart.AddDays(7);
            }

            await LoadScheduleAsync();
        }
    }
}