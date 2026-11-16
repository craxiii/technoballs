using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Techno.Services;

namespace Techno.Windows.Controls
{
    public partial class TrainingCatalogModal : UserControl
    {
        private readonly DatabaseService _db = new DatabaseService();
        private List<TrainingCatalogRuleItem> _allRules = new();
        private string _activeFilter = "ALL";
        private bool _isPopulatingRoles;

        public TrainingCatalogModal()
        {
            InitializeComponent();
        }

        public async Task OpenAsync()
        {
            CatalogOverlay.Visibility = Visibility.Visible;
            CatalogScrollViewer?.ScrollToTop();
            await LoadCatalogAsync();
        }

        private async Task LoadCatalogAsync()
        {
            try
            {
                _allRules = await _db.GetTrainingCatalogRulesAsync();
                PopulateRoleDropdown();
                ApplyFilter();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unable to load Training Catalog: {ex.Message}", "Catalog Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PopulateRoleDropdown()
        {
            string? previousSelection = CmbRoleFilter.SelectedItem as string;

            var distinctRoles = _allRules
                .SelectMany(r => r.RoleCodes)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var options = new List<string> { "All Positions" };
            options.AddRange(distinctRoles.Select(r => $"Position: {r}"));

            _isPopulatingRoles = true;
            try
            {
                CmbRoleFilter.ItemsSource = options;
                if (!string.IsNullOrEmpty(previousSelection) && options.Contains(previousSelection))
                    CmbRoleFilter.SelectedItem = previousSelection;
                else
                    CmbRoleFilter.SelectedIndex = 0;
            }
            finally
            {
                _isPopulatingRoles = false;
            }
        }

        private void ApplyFilter()
        {
            string query = (TxtSearch.Text ?? string.Empty).Trim();
            TxtSearchPlaceholder.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;

            IEnumerable<TrainingCatalogRuleItem> filtered = _allRules;

            if (_activeFilter == "INTERNAL")
                filtered = filtered.Where(r => !r.IsExternalLicence);
            else if (_activeFilter == "LICENCES")
                filtered = filtered.Where(r => r.IsExternalLicence);

            if (CmbRoleFilter.SelectedItem is string roleSelection
                && roleSelection.StartsWith("Position: ", StringComparison.OrdinalIgnoreCase))
            {
                string selectedRole = roleSelection.Substring("Position: ".Length).Trim();
                filtered = filtered.Where(r =>
                    r.RoleCodes.Count == 0
                    || r.RoleCodes.Contains(selectedRole, StringComparer.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrEmpty(query))
            {
                filtered = filtered.Where(r =>
                    r.Code.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || r.RequiredRoles.Contains(query, StringComparison.OrdinalIgnoreCase));
            }

            var rows = filtered.Select(r => new CatalogDisplayRow(r)).ToList();
            CatalogItemsControl.ItemsSource = rows;
            TxtCatalogCount.Text = $"Showing {rows.Count} of {_allRules.Count} course{(_allRules.Count == 1 ? "" : "s")}";
        }

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

        private void CmbRoleFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isPopulatingRoles) return;
            ApplyFilter();
        }

        private void BtnFilter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn) return;

            BtnFilterAll.Tag = null;
            BtnFilterInternal.Tag = null;
            BtnFilterLicences.Tag = null;
            btn.Tag = "Active";

            _activeFilter = btn == BtnFilterInternal ? "INTERNAL"
                          : btn == BtnFilterLicences ? "LICENCES"
                          : "ALL";

            ApplyFilter();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => CatalogOverlay.Visibility = Visibility.Collapsed;

        private void CatalogOverlay_MouseDown(object sender, MouseButtonEventArgs e) => CatalogOverlay.Visibility = Visibility.Collapsed;

        private void CatalogCard_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;
    }

    public class CatalogDisplayRow
    {
        public CatalogDisplayRow(TrainingCatalogRuleItem item)
        {
            Code = item.Code;
            Name = item.Name;
            ValidityDisplay = item.ValidityDisplay;
            DurationDisplay = item.DurationDisplay;
            RequiredRoles = item.RequiredRoles;
            SubnoteDisplay = item.SubnoteDisplay;
            SubnoteVisibility = string.IsNullOrWhiteSpace(item.SubnoteDisplay)
                ? Visibility.Collapsed
                : Visibility.Visible;
            DurationBrush = item.IsExternalLicence
                ? new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8))
                : new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
        }

        public string Code { get; }
        public string Name { get; }
        public string ValidityDisplay { get; }
        public string DurationDisplay { get; }
        public string RequiredRoles { get; }
        public string SubnoteDisplay { get; }
        public Visibility SubnoteVisibility { get; }
        public Brush DurationBrush { get; }
    }
}