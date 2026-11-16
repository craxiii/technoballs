using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Techno.Models;
using Techno.Services;

namespace Techno.Windows.Controls.GuestFeatures
{
    public partial class RequestTraining : UserControl, INotifyPropertyChanged
    {
        private readonly DatabaseService _db = new DatabaseService();
        private UserProfile? _currentUser;
        private List<TrainingCourseOptionItem> _courseOptions = new();
        private int _latestAffectedShiftsCount;
        private MechanicTrainingRequestRow? _selectedDetailRequest;

        public ObservableCollection<MechanicTrainingRequestRow> MyRequests { get; set; } = new();

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public RequestTraining()
        {
            InitializeComponent();
            DataContext = this;
            DpPreferredStartDate.SelectedDate = DateTime.Today.AddDays(7);
        }

        public RequestTraining(UserProfile user) : this()
        {
            InitializeUser(user);
        }

        public void InitializeUser(UserProfile user)
        {
            _currentUser = user;
            _ = LoadRequestTrainingDataAsync();
        }

        public async Task LoadRequestTrainingDataAsync()
        {
            if (_currentUser == null) return;

            try
            {
                string identityTag = await _db.GetMechanicIdentityTagAsync(_currentUser.Id);
                TxtMechanicIdentity.Text = $"{_currentUser.Name} • {identityTag}";

                int? previousQualId = (CmbCourses.SelectedItem as TrainingCourseOptionItem)?.QualificationId;
                _courseOptions = await _db.GetMechanicTrainingCourseOptionsAsync(_currentUser.Id);
                CmbCourses.ItemsSource = _courseOptions;

                bool hasEligibleCourses = _courseOptions.Count > 0;
                CmbCourses.IsEnabled = hasEligibleCourses;
                DpPreferredStartDate.IsEnabled = hasEligibleCourses;
                BtnSendRequest.IsEnabled = hasEligibleCourses;

                if (hasEligibleCourses)
                {
                    int targetIdx = previousQualId.HasValue
                        ? _courseOptions.FindIndex(c => c.QualificationId == previousQualId.Value)
                        : 0;
                    CmbCourses.SelectedIndex = targetIdx >= 0 ? targetIdx : 0;
                }
                else
                {
                    CmbCourses.SelectedIndex = -1;
                }

                var requests = await _db.GetMechanicTrainingRequestsAsync(_currentUser.Id);
                MyRequests = new ObservableCollection<MechanicTrainingRequestRow>(requests);
                OnPropertyChanged(nameof(MyRequests));

                await UpdateShiftImpactPreviewAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[RequestTraining Load Error]: {ex.Message}");
            }
        }

        private async void CmbCourses_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            await UpdateShiftImpactPreviewAsync();
        }

        private async void DpPreferredStartDate_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
        {
            await UpdateShiftImpactPreviewAsync();
        }

        private async Task UpdateShiftImpactPreviewAsync()
        {
            if (_currentUser == null || CmbCourses.SelectedItem is not TrainingCourseOptionItem selectedCourse)
            {
                TxtImpactSummary.Text = "No eligible certificates available. You can request training once per certificate within 90 days before expiry.";
                _latestAffectedShiftsCount = 0;
                return;
            }

            int durationDays = selectedCourse.DurationDays > 0 ? selectedCourse.DurationDays : 2;
            DateTime startDate = (DpPreferredStartDate.SelectedDate ?? DateTime.Today.AddDays(7)).Date;
            DateTime endDate = startDate.AddDays(durationDays - 1);

            try
            {
                _latestAffectedShiftsCount = await _db.CountMechanicWorkingShiftsInRangeAsync(_currentUser.Id, startDate, endDate);
            }
            catch
            {
                _latestAffectedShiftsCount = 0;
            }

            TxtImpactSummary.Text =
                $"Duration: {durationDays} day{(durationDays == 1 ? "" : "s")}. " +
                $"{_latestAffectedShiftsCount} of your rostered shift{(_latestAffectedShiftsCount == 1 ? "" : "s")} in that period would change to Training.";
        }

        private async void BtnSendRequest_Click(object sender, RoutedEventArgs e)
        {
            if (_currentUser == null) return;

            if (CmbCourses.SelectedItem is not TrainingCourseOptionItem selectedCourse)
            {
                MessageBox.Show("No eligible certificate is selected.", "Course Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!DpPreferredStartDate.SelectedDate.HasValue)
            {
                MessageBox.Show("Please select a preferred start date.", "Start Date Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            DateTime startDate = DpPreferredStartDate.SelectedDate.Value.Date;
            int durationDays = selectedCourse.DurationDays > 0 ? selectedCourse.DurationDays : 2;

            BtnSendRequest.IsEnabled = false;

            try
            {
                await _db.SubmitTrainingRequestAsync(
                    _currentUser.Id,
                    selectedCourse.QualificationId,
                    startDate,
                    durationDays,
                    _latestAffectedShiftsCount);

                await LoadRequestTrainingDataAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Request Notice", MessageBoxButton.OK, MessageBoxImage.Warning);
                await LoadRequestTrainingDataAsync();
            }
        }

        #region Request Detail Modal Handlers

        private static SolidColorBrush FreezeBrush(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        private void BtnRequestItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not MechanicTrainingRequestRow req) return;

            _selectedDetailRequest = req;

            TxtModalCourseTitle.Text = req.CourseHeader;
            TxtModalStatus.Text = req.Status;
            TxtModalDateRange.Text = req.DateRangeText;
            TxtModalDuration.Text = req.DurationText;
            TxtModalSubmitted.Text = req.SubmittedAtText;
            TxtModalReviewed.Text = req.ReviewedAtText;
            TxtModalShiftImpact.Text = req.ShiftImpactDetailText;
            TxtModalRemarks.Text = req.DecisionNoteDisplay;

            if (req.Status.Equals("APPROVED", StringComparison.OrdinalIgnoreCase))
            {
                ModalStatusBadge.Background = FreezeBrush("#064E3B");
                ModalStatusBadge.BorderBrush = FreezeBrush("#10B981");
                TxtModalStatus.Foreground = FreezeBrush("#34D399");
            }
            else if (req.Status.Equals("REJECTED", StringComparison.OrdinalIgnoreCase))
            {
                ModalStatusBadge.Background = FreezeBrush("#3B1E22");
                ModalStatusBadge.BorderBrush = FreezeBrush("#FB7185");
                TxtModalStatus.Foreground = FreezeBrush("#FB7185");
            }
            else
            {
                ModalStatusBadge.Background = FreezeBrush("#451A03");
                ModalStatusBadge.BorderBrush = FreezeBrush("#D97706");
                TxtModalStatus.Foreground = FreezeBrush("#FBBF24");
            }

            BtnCancelPendingRequest.Visibility = req.IsPending ? Visibility.Visible : Visibility.Collapsed;
            RequestDetailOverlay.Visibility = Visibility.Visible;
        }

        private async void BtnCancelPendingRequest_Click(object sender, RoutedEventArgs e)
        {
            if (_currentUser == null || _selectedDetailRequest == null || !_selectedDetailRequest.IsPending) return;

            var confirm = MessageBox.Show(
                $"Cancel your pending training request for {_selectedDetailRequest.Code}?",
                "Cancel Training Request",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            BtnCancelPendingRequest.IsEnabled = false;
            try
            {
                await _db.CancelPendingTrainingRequestAsync(
                    _selectedDetailRequest.Id,
                    _currentUser.Id,
                    _selectedDetailRequest.QualificationId);

                RequestDetailOverlay.Visibility = Visibility.Collapsed;
                _selectedDetailRequest = null;
                await LoadRequestTrainingDataAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unable to cancel request: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnCancelPendingRequest.IsEnabled = true;
            }
        }

        private void BtnCloseDetailModal_Click(object sender, RoutedEventArgs e)
        {
            RequestDetailOverlay.Visibility = Visibility.Collapsed;
            _selectedDetailRequest = null;
        }

        private void RequestDetailOverlay_BackdropClick(object sender, MouseButtonEventArgs e)
        {
            RequestDetailOverlay.Visibility = Visibility.Collapsed;
            _selectedDetailRequest = null;
        }

        private void ModalCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
        }

        #endregion
    }
}