using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Techno.Models
{
    public class ShiftOption : INotifyPropertyChanged
    {
        public string Name { get; set; } = string.Empty;

        private bool _isEnabled = true;
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    OnPropertyChanged(nameof(IsEnabled));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class DayCoverage : INotifyPropertyChanged
    {
        public DateTime Date { get; set; }
        public string DayName { get; set; } = string.Empty;
        public int DayNumber { get; set; }

        private string _morningText = "0/15";
        public string MorningCoverageText
        {
            get => _morningText;
            set { _morningText = value; OnPropertyChanged(nameof(MorningCoverageText)); }
        }

        private bool _isMorningCompliant;
        public bool IsMorningCompliant
        {
            get => _isMorningCompliant;
            set { _isMorningCompliant = value; OnPropertyChanged(nameof(IsMorningCompliant)); }
        }

        private string _afternoonText = "0/15";
        public string AfternoonCoverageText
        {
            get => _afternoonText;
            set { _afternoonText = value; OnPropertyChanged(nameof(AfternoonCoverageText)); }
        }

        private bool _isAfternoonCompliant;
        public bool IsAfternoonCompliant
        {
            get => _isAfternoonCompliant;
            set { _isAfternoonCompliant = value; OnPropertyChanged(nameof(IsAfternoonCompliant)); }
        }

        private string _nightText = "0/15";
        public string NightCoverageText
        {
            get => _nightText;
            set { _nightText = value; OnPropertyChanged(nameof(NightCoverageText)); }
        }

        private bool _isNightCompliant;
        public bool IsNightCompliant
        {
            get => _isNightCompliant;
            set { _isNightCompliant = value; OnPropertyChanged(nameof(IsNightCompliant)); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class MechanicDayShift : INotifyPropertyChanged
    {
        private string _selectedShift = "Off";
        public string SelectedShift
        {
            get => _selectedShift;
            set
            {
                if (_selectedShift != value)
                {
                    _selectedShift = value;
                    OnPropertyChanged(nameof(SelectedShift));
                }
            }
        }

        public ObservableCollection<ShiftOption> Options { get; set; } = new();

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class MechanicRosterRow
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string PrimaryRole { get; set; } = string.Empty;
        public string QualificationStatus { get; set; } = "VALID";
        public bool IsCoreExpired { get; set; }

        public MechanicDayShift[] Days { get; set; } = new MechanicDayShift[7];

        public MechanicRosterRow()
        {
            for (int i = 0; i < 7; i++)
            {
                Days[i] = new MechanicDayShift();
            }
        }
    }

    public class ExpiredCertDetail
    {
        public string CertId { get; set; } = string.Empty;
        public DateTime? IssuedDate { get; set; }
        public DateTime? ExpiryDate { get; set; }
    }

    public class QualificationAlert
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string PrimaryRole { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;

        public string AmtLicense { get; set; } = string.Empty;
        public string CertId { get; set; } = string.Empty;
        public DateTime? IssuedDate { get; set; }
        public DateTime? ExpiryDate { get; set; }
        public string AffectedShift { get; set; } = string.Empty;

        public List<ExpiredCertDetail> ExpiredCertificates { get; set; } = new();
    }
}