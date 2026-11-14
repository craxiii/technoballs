using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Techno.Models;
using Techno.Services;

namespace Techno.Windows.Controls.GuestFeatures
{
    public partial class Certificates : UserControl, INotifyPropertyChanged
    {
        private readonly DatabaseService _db = new DatabaseService();
        private readonly CertificateVerificationService _verifier = new CertificateVerificationService();

        private UserProfile? _currentUser;
        private List<QualificationCatalogItem> _catalogItems = new();
        private byte[]? _selectedFileBytes;
        private string? _selectedFileName;
        private CertificateVerificationResult? _latestVerification;

        public ObservableCollection<MechanicCertificateRow> MyCertificates { get; set; } = new();
        public ObservableCollection<MechanicSubmissionRow> MySubmissions { get; set; } = new();

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public Certificates()
        {
            InitializeComponent();
            DataContext = this;
        }

        public Certificates(UserProfile user) : this()
        {
            InitializeUser(user);
        }

        public void InitializeUser(UserProfile user)
        {
            _currentUser = user;
            _ = LoadCertificatesDataAsync();
        }

        public async Task LoadCertificatesDataAsync()
        {
            if (_currentUser == null) return;

            try
            {
                string identityTag = await _db.GetMechanicIdentityTagAsync(_currentUser.Id);
                TxtMechanicIdentity.Text = $"{_currentUser.Name} • {identityTag}";

                _catalogItems = await _db.GetQualificationCatalogAsync();
                CmbCatalogCourses.ItemsSource = _catalogItems;
                if (_catalogItems.Count > 0 && CmbCatalogCourses.SelectedIndex < 0)
                {
                    CmbCatalogCourses.SelectedIndex = 0;
                }

                var certs = await _db.GetMechanicCertificatesAsync(_currentUser.Id);
                MyCertificates = new ObservableCollection<MechanicCertificateRow>(certs);
                OnPropertyChanged(nameof(MyCertificates));

                var subs = await _db.GetMechanicSubmissionsAsync(_currentUser.Id);
                MySubmissions = new ObservableCollection<MechanicSubmissionRow>(subs);
                OnPropertyChanged(nameof(MySubmissions));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Certificates Load Error]: {ex.Message}");
            }
        }

        private void BtnOpenUploadModal_Click(object sender, RoutedEventArgs e)
        {
            _selectedFileBytes = null;
            _selectedFileName = null;
            _latestVerification = null;

            TxtSelectedFileName.Text = "No file selected...";
            VerificationPreviewBox.Visibility = Visibility.Collapsed;
            BtnSubmitCertificate.IsEnabled = false;
            UploadModalOverlay.Visibility = Visibility.Visible;
        }

        private void BtnCloseModal_Click(object sender, RoutedEventArgs e)
        {
            UploadModalOverlay.Visibility = Visibility.Collapsed;
        }

        private async void BtnBrowseFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select Standardized Certificate PDF",
                Filter = "PDF Certificate Files (*.pdf)|*.pdf"
            };

            if (dialog.ShowDialog() == true)
            {
                if (!Path.GetExtension(dialog.FileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show("Only PDF certificate files are accepted.", "Invalid File Type", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _selectedFileName = Path.GetFileName(dialog.FileName);
                _selectedFileBytes = await File.ReadAllBytesAsync(dialog.FileName);
                TxtSelectedFileName.Text = _selectedFileName;

                await RunFirstStepVerificationAsync();
            }
        }

        private async void CmbCatalogCourses_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_selectedFileBytes != null && !string.IsNullOrEmpty(_selectedFileName))
            {
                await RunFirstStepVerificationAsync();
            }
        }

        private async Task RunFirstStepVerificationAsync()
        {
            if (_currentUser == null || _selectedFileBytes == null || string.IsNullOrEmpty(_selectedFileName))
                return;

            if (CmbCatalogCourses.SelectedItem is not QualificationCatalogItem selectedCourse)
                return;

            int expectedNextSerial = await _db.GetNextExpectedSerialNumberAsync(selectedCourse.Id, selectedCourse.Code);

            _latestVerification = await _verifier.VerifyCertificateAsync(
                _selectedFileBytes,
                _selectedFileName,
                _currentUser,
                selectedCourse,
                _catalogItems,
                expectedNextSerial);

            VerificationPreviewBox.Visibility = Visibility.Visible;
            TxtPreviewBadge.Text = _latestVerification.VerificationBadge;
            TxtPreviewSummary.Text = _latestVerification.VerificationSummary;

            if (_latestVerification.VerificationBadge == "ALL CHECKS PASSED")
            {
                PreviewBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(0x06, 0x4E, 0x3B));
                TxtPreviewBadge.Foreground = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));
            }
            else if (_latestVerification.VerificationBadge == "COULD NOT READ" || _latestVerification.VerificationBadge == "INVALID FORMAT")
            {
                PreviewBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(0x3B, 0x1E, 0x22));
                TxtPreviewBadge.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0x71, 0x85));
            }
            else
            {
                PreviewBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(0x45, 0x1A, 0x03));
                TxtPreviewBadge.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
            }

            TxtRuleName.Text = $"Name: {_latestVerification.CheckNameStatus}";
            TxtRuleCertId.Text = $"Cert ID: {_latestVerification.CheckCertIdStatus}";
            TxtRuleSerial.Text = $"Serial: {_latestVerification.CheckSerialStatus}";
            TxtRuleDate.Text = $"Completed: {_latestVerification.CheckCompletionStatus}";
            TxtRuleValidUntil.Text = $"Valid Until: {_latestVerification.CheckValidUntilStatus}";

            BtnSubmitCertificate.IsEnabled = true;
        }

        private async void BtnSubmitCertificate_Click(object sender, RoutedEventArgs e)
        {
            if (_currentUser == null || _selectedFileBytes == null || string.IsNullOrEmpty(_selectedFileName) || _latestVerification == null)
                return;

            if (CmbCatalogCourses.SelectedItem is not QualificationCatalogItem selectedCourse)
                return;

            BtnSubmitCertificate.IsEnabled = false;

            try
            {
                string base64 = Convert.ToBase64String(_selectedFileBytes);
                await _db.SubmitCertificateForApprovalAsync(
                    _currentUser.Id,
                    selectedCourse.Id,
                    _selectedFileName,
                    base64,
                    _latestVerification);

                UploadModalOverlay.Visibility = Visibility.Collapsed;
                await LoadCertificatesDataAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to submit certificate: {ex.Message}", "Upload Error", MessageBoxButton.OK, MessageBoxImage.Error);
                BtnSubmitCertificate.IsEnabled = true;
            }
        }
    }
}