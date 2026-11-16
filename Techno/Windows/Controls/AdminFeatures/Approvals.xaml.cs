using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Techno.Services;

namespace Techno.Windows.Controls.AdminFeatures
{
    public partial class Approvals : UserControl, INotifyPropertyChanged
    {
        private readonly DatabaseService _db = new DatabaseService();
        private bool _isLoading;

        public ObservableCollection<PendingCertificateItem> PendingCertificates { get; set; } = new();
        public ObservableCollection<VerificationComparisonRow> ComparisonRows { get; set; } = new();
        public ObservableCollection<PendingTrainingRequestItem> PendingTrainingRequests { get; set; } = new();

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public Approvals()
        {
            InitializeComponent();
            DataContext = this;
            Loaded += async (s, e) => await LoadApprovalsDataAsync();
        }

        public Task LoadApprovalsQueueAsync() => LoadApprovalsDataAsync();

        public Task RefreshApprovalsAsync() => LoadApprovalsDataAsync();

        public async Task LoadApprovalsDataAsync()
        {
            if (_isLoading) return;
            _isLoading = true;

            try
            {
                var certs = await _db.GetPendingCertificateSubmissionsAsync();
                PendingCertificates = new ObservableCollection<PendingCertificateItem>(certs);
                OnPropertyChanged(nameof(PendingCertificates));
                BtnTabCertificates.Content = $"Training Certificates ({PendingCertificates.Count})";

                var requests = await _db.GetPendingTrainingRequestsAsync();
                PendingTrainingRequests = new ObservableCollection<PendingTrainingRequestItem>(requests);
                OnPropertyChanged(nameof(PendingTrainingRequests));
                BtnTabTrainingRequests.Content = $"Training Requests ({PendingTrainingRequests.Count})";

                UpdateCertificatePanelVisibility();
                UpdateTrainingRequestsPanelVisibility();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Approvals Load Error]: {ex.Message}");
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void BtnTabCertificates_Click(object sender, RoutedEventArgs e)
        {
            BtnTabCertificates.Tag = "Active";
            BtnTabTrainingRequests.Tag = null;
            TxtHeaderSubtitle.Text = "Check the certificate, then decide";

            PanelCertificates.Visibility = Visibility.Visible;
            PanelTrainingRequests.Visibility = Visibility.Collapsed;
        }

        private void BtnTabTrainingRequests_Click(object sender, RoutedEventArgs e)
        {
            BtnTabCertificates.Tag = null;
            BtnTabTrainingRequests.Tag = "Active";
            TxtHeaderSubtitle.Text = "Review the training request and schedule date, then decide";

            PanelCertificates.Visibility = Visibility.Collapsed;
            PanelTrainingRequests.Visibility = Visibility.Visible;
        }

        #region Training Certificates Queue

        private void UpdateCertificatePanelVisibility()
        {
            if (PendingCertificates.Count == 0)
            {
                EmptyCertificatesState.Visibility = Visibility.Visible;
                CertSplitView.Visibility = Visibility.Collapsed;
            }
            else
            {
                EmptyCertificatesState.Visibility = Visibility.Collapsed;
                CertSplitView.Visibility = Visibility.Visible;
                if (LstPendingCertificates.SelectedIndex < 0)
                {
                    LstPendingCertificates.SelectedIndex = 0;
                }
            }
        }

        private void LstPendingCertificates_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LstPendingCertificates.SelectedItem is not PendingCertificateItem item) return;

            TxtCertMechName.Text = item.MechanicName;
            TxtCertSubline.Text = $"{item.HeaderSubline} • {item.UploadedFullText}";
            TxtCertVerificationSummary.Text = string.IsNullOrWhiteSpace(item.VerificationSummary)
                ? $"Verification status: {item.VerificationBadge}"
                : item.VerificationSummary;
            TxtCertMetaLine.Text = $"{item.PreviousExpiryText} • Interval: {item.IntervalText}";
            TxtCertReviewerNote.Text = string.Empty;

            ComparisonRows = new ObservableCollection<VerificationComparisonRow>
            {
                new VerificationComparisonRow
                {
                    FieldName = "Mechanic Name",
                    CertificateValue = item.ExtractedName,
                    CheckResult = item.CheckNameStatus,
                    SystemRecord = item.MechanicName
                },
                new VerificationComparisonRow
                {
                    FieldName = "Course / Cert ID",
                    CertificateValue = item.ExtractedCertId,
                    CheckResult = item.CheckCertIdStatus,
                    SystemRecord = item.CourseCode
                },
                new VerificationComparisonRow
                {
                    FieldName = "Serial Number",
                    CertificateValue = item.ExtractedSerial,
                    CheckResult = item.CheckSerialStatus,
                    SystemRecord = "Sequential check"
                },
                new VerificationComparisonRow
                {
                    FieldName = "Completion Date",
                    CertificateValue = item.CompletionDateText,
                    CheckResult = item.CheckCompletionStatus,
                    SystemRecord = item.SubmittedAt.ToString("dd MMM yyyy")
                },
                new VerificationComparisonRow
                {
                    FieldName = "Valid Until",
                    CertificateValue = item.ValidUntilText,
                    CheckResult = item.CheckValidUntilStatus,
                    SystemRecord = item.IntervalText
                }
            };
            OnPropertyChanged(nameof(ComparisonRows));
        }

        private void BtnOpenCertPdf_Click(object sender, RoutedEventArgs e)
        {
            if (LstPendingCertificates.SelectedItem is not PendingCertificateItem item || string.IsNullOrWhiteSpace(item.FileBase64))
            {
                MessageBox.Show("No PDF file is attached to this submission.", "File Missing", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                byte[] pdfBytes = Convert.FromBase64String(item.FileBase64);
                string safeName = string.IsNullOrWhiteSpace(item.FileName) ? $"cert_{item.SubmissionId}.pdf" : item.FileName;
                string tempPath = Path.Combine(Path.GetTempPath(), $"Techno_{item.SubmissionId}_{safeName}");
                File.WriteAllBytes(tempPath, pdfBytes);

                Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unable to open PDF preview: {ex.Message}", "PDF Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnApproveCert_Click(object sender, RoutedEventArgs e)
        {
            if (LstPendingCertificates.SelectedItem is not PendingCertificateItem item) return;

            BtnApproveCert.IsEnabled = false;
            try
            {
                await _db.ApproveCertificateSubmissionAsync(item);
                await LoadApprovalsDataAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to approve certificate: {ex.Message}", "Approval Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnApproveCert.IsEnabled = true;
            }
        }

        private async void BtnReturnCert_Click(object sender, RoutedEventArgs e)
        {
            if (LstPendingCertificates.SelectedItem is not PendingCertificateItem item) return;

            if (string.IsNullOrWhiteSpace(TxtCertReviewerNote.Text))
            {
                MessageBox.Show("Please enter a reviewer note explaining why the certificate is being returned.", "Note Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            BtnReturnCert.IsEnabled = false;
            try
            {
                await _db.ReturnCertificateSubmissionAsync(item.SubmissionId, TxtCertReviewerNote.Text);
                await LoadApprovalsDataAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to return certificate: {ex.Message}", "Return Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnReturnCert.IsEnabled = true;
            }
        }

        #endregion

        #region Training Requests Queue

        private void UpdateTrainingRequestsPanelVisibility()
        {
            if (PendingTrainingRequests.Count == 0)
            {
                EmptyTrainingRequestsState.Visibility = Visibility.Visible;
                TrainingSplitView.Visibility = Visibility.Collapsed;
            }
            else
            {
                EmptyTrainingRequestsState.Visibility = Visibility.Collapsed;
                TrainingSplitView.Visibility = Visibility.Visible;
                if (LstPendingTrainingRequests.SelectedIndex < 0)
                {
                    LstPendingTrainingRequests.SelectedIndex = 0;
                }
            }
        }

        private void LstPendingTrainingRequests_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LstPendingTrainingRequests.SelectedItem is not PendingTrainingRequestItem req) return;

            TxtReqMechName.Text = req.MechanicName;
            TxtReqCourseSubline.Text = req.HeaderSubline;
            TxtReqSubmittedFull.Text = req.SubmittedFullText;
            TxtReqExpiryContext.Text = req.ExpiryContextText;
            TxtReqDuration.Text = req.DurationText;
            TxtReqShiftImpact.Text = req.ShiftImpactText;
            DpApprovedStartDate.SelectedDate = req.PreferredStartDate;
            TxtReqReviewerNote.Text = string.Empty;
        }

        private async void BtnApproveTraining_Click(object sender, RoutedEventArgs e)
        {
            if (LstPendingTrainingRequests.SelectedItem is not PendingTrainingRequestItem req) return;

            if (!DpApprovedStartDate.SelectedDate.HasValue)
            {
                MessageBox.Show("Please confirm a training start date.", "Date Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            BtnApproveTraining.IsEnabled = false;
            try
            {
                await _db.ApproveTrainingRequestAsync(
                    req.RequestId,
                    req.UserId,
                    req.QualificationId,
                    DpApprovedStartDate.SelectedDate.Value.Date,
                    req.DurationDays);

                await LoadApprovalsDataAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to approve training request: {ex.Message}", "Approval Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnApproveTraining.IsEnabled = true;
            }
        }

        private async void BtnDeclineTraining_Click(object sender, RoutedEventArgs e)
        {
            if (LstPendingTrainingRequests.SelectedItem is not PendingTrainingRequestItem req) return;

            if (string.IsNullOrWhiteSpace(TxtReqReviewerNote.Text))
            {
                MessageBox.Show("Please enter a manager note explaining why this training request is declined.", "Note Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            BtnDeclineTraining.IsEnabled = false;
            try
            {
                await _db.DeclineTrainingRequestAsync(
                    req.RequestId,
                    req.UserId,
                    req.QualificationId,
                    TxtReqReviewerNote.Text);

                await LoadApprovalsDataAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to decline training request: {ex.Message}", "Decline Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnDeclineTraining.IsEnabled = true;
            }
        }

        #endregion
    }
}