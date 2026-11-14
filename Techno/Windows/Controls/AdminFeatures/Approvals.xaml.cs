using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Techno.Services;

namespace Techno.Windows.Controls.AdminFeatures
{
    public partial class Approvals : UserControl, INotifyPropertyChanged
    {
        private readonly DatabaseService _db = new DatabaseService();
        private PendingCertificateItem? _selectedSubmission;

        public ObservableCollection<PendingCertificateItem> PendingItems { get; set; } = new();
        public ObservableCollection<VerificationComparisonRow> ComparisonRows { get; set; } = new();

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public Approvals()
        {
            InitializeComponent();
            DataContext = this;
            _ = LoadApprovalsQueueAsync();
        }

        public async Task LoadApprovalsQueueAsync()
        {
            try
            {
                var items = await _db.GetPendingCertificateSubmissionsAsync();
                PendingItems = new ObservableCollection<PendingCertificateItem>(items);
                OnPropertyChanged(nameof(PendingItems));

                TxtQueueTabCount.Text = $"Training Certificates ({PendingItems.Count})";

                if (PendingItems.Count == 0)
                {
                    EmptyQueuePanel.Visibility = Visibility.Visible;
                    InspectionContentGrid.Visibility = Visibility.Collapsed;
                    _selectedSubmission = null;
                }
                else
                {
                    EmptyQueuePanel.Visibility = Visibility.Collapsed;
                    InspectionContentGrid.Visibility = Visibility.Visible;
                    LstPendingSubmissions.SelectedIndex = 0;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Approvals Load Error]: {ex.Message}");
            }
        }

        private void LstPendingSubmissions_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LstPendingSubmissions.SelectedItem is not PendingCertificateItem item)
                return;

            _selectedSubmission = item;
            TxtReturnReason.Text = string.Empty;

            TxtInspectName.Text = item.MechanicName;
            TxtInspectSubline.Text = item.HeaderSubline;
            TxtInspectBadge.Text = item.VerificationBadge;
            TxtInspectUploadedOn.Text = item.UploadedFullText;

            if (item.BadgeCategory == "Passed")
            {
                InspectBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(0x06, 0x4E, 0x3B));
                TxtInspectBadge.Foreground = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));

                WhatIsNeededBanner.Background = new SolidColorBrush(Color.FromRgb(0x06, 0x4E, 0x3B));
                WhatIsNeededBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
                TxtBannerTitle.Foreground = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));
            }
            else if (item.BadgeCategory == "Failed")
            {
                InspectBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(0x3B, 0x1E, 0x22));
                TxtInspectBadge.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0x71, 0x85));

                WhatIsNeededBanner.Background = new SolidColorBrush(Color.FromRgb(0x3B, 0x1E, 0x22));
                WhatIsNeededBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(0xFB, 0x71, 0x85));
                TxtBannerTitle.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0x71, 0x85));
            }
            else
            {
                InspectBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(0x45, 0x1A, 0x03));
                TxtInspectBadge.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));

                WhatIsNeededBanner.Background = new SolidColorBrush(Color.FromRgb(0x45, 0x1A, 0x03));
                WhatIsNeededBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x06));
                TxtBannerTitle.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
            }

            TxtBannerBody.Text = item.VerificationSummary;

            ComparisonRows = new ObservableCollection<VerificationComparisonRow>
            {
                new()
                {
                    FieldName = "Name",
                    CertificateValue = item.ExtractedName,
                    CheckResult = item.CheckNameStatus,
                    SystemRecord = $"{item.MechanicName} ({item.EmployeeCode})"
                },
                new()
                {
                    FieldName = "Certificate ID",
                    CertificateValue = item.ExtractedCertId,
                    CheckResult = item.CheckCertIdStatus,
                    SystemRecord = $"Catalog {item.CourseCode}"
                },
                new()
                {
                    FieldName = "Serial Number",
                    CertificateValue = item.ExtractedSerial,
                    CheckResult = item.CheckSerialStatus,
                    SystemRecord = $"Progressive sequence for {item.CourseCode}"
                },
                new()
                {
                    FieldName = "Completion Date",
                    CertificateValue = item.CompletionDateText,
                    CheckResult = item.CheckCompletionStatus,
                    SystemRecord = item.PreviousExpiryText
                },
                new()
                {
                    FieldName = "Valid Until",
                    CertificateValue = item.ValidUntilText,
                    CheckResult = item.CheckValidUntilStatus,
                    SystemRecord = item.IntervalText
                }
            };
            OnPropertyChanged(nameof(ComparisonRows));

            DateTime projectedValidUntil = item.CalculatedValidUntil
                ?? (item.ExtractedCompletionDate ?? item.SubmittedAt.Date).AddDays(item.ExpirationDays);

            string shiftNote = item.FlaggedShiftsCount > 0
                ? $" and the {item.FlaggedShiftsCount} flagged shift{(item.FlaggedShiftsCount == 1 ? "" : "s")} in the roster clear."
                : ".";

            TxtIfApprovedSummary.Text =
                $"Valid until {projectedValidUntil:dd MMM yyyy}. {item.MechanicName}'s {item.CourseName} ({item.CourseCode}) is reinstated today{shiftNote}";
        }

        private void BtnOpenSoftCopy_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedSubmission == null || string.IsNullOrWhiteSpace(_selectedSubmission.FileBase64))
                return;

            try
            {
                byte[] bytes = Convert.FromBase64String(_selectedSubmission.FileBase64);
                string safeName = $"{_selectedSubmission.SubmissionId}_{Path.GetFileName(_selectedSubmission.FileName)}";
                string tempPath = Path.Combine(Path.GetTempPath(), safeName);
                File.WriteAllBytes(tempPath, bytes);

                Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not open certificate soft copy: {ex.Message}", "File Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void BtnApproveCertificate_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedSubmission == null) return;

            BtnApproveCertificate.IsEnabled = false;
            BtnReturnToMechanic.IsEnabled = false;

            try
            {
                await _db.ApproveCertificateSubmissionAsync(_selectedSubmission);
                await LoadApprovalsQueueAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to approve certificate: {ex.Message}", "Approval Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnApproveCertificate.IsEnabled = true;
                BtnReturnToMechanic.IsEnabled = true;
            }
        }

        private async void BtnReturnToMechanic_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedSubmission == null) return;

            if (string.IsNullOrWhiteSpace(TxtReturnReason.Text))
            {
                MessageBox.Show("Please enter a return reason (e.g., Serial number unreadable) before returning to the mechanic.",
                    "Reason Required", MessageBoxButton.OK, MessageBoxImage.Information);
                TxtReturnReason.Focus();
                return;
            }

            BtnApproveCertificate.IsEnabled = false;
            BtnReturnToMechanic.IsEnabled = false;

            try
            {
                await _db.ReturnCertificateSubmissionAsync(_selectedSubmission.SubmissionId, TxtReturnReason.Text);
                await LoadApprovalsQueueAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to return submission: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnApproveCertificate.IsEnabled = true;
                BtnReturnToMechanic.IsEnabled = true;
            }
        }
    }
}