using Avalonia.Data;
using v2rayN.Desktop.ViewModels;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

/// <summary>
/// ThemeSettingView.xaml
/// </summary>
public partial class ThemeSettingView : ReactiveUserControl<ThemeSettingViewModel>
{
    private TopLevel? _chooserOwner;

    public ThemeSettingView()
    {
        InitializeComponent();
        ViewModel = new ThemeSettingViewModel();

        GlassAppearance.UseScenes(cmbCurrentTheme);
        cmbCurrentTheme.SelectionChanged += async (_, _) =>
        {
            if (cmbCurrentTheme.SelectedValue is not string selected || selected == ThemeSettingViewModel.ReadScene()) return;
            cmbCurrentTheme.IsEnabled = false;
            try
            {
                await ThemeSettingViewModel.SetSceneAsync(selected);
                cmbCurrentTheme.SelectedValue = ThemeSettingViewModel.ReadScene();
            }
            finally { cmbCurrentTheme.IsEnabled = true; }
        };
        cmbCurrentFontSize.ItemsSource = Enumerable.Range(Global.MinFontSize, Global.MinFontSizeCount).ToList();
        cmbCurrentLanguage.ItemsSource = DesktopLiveLanguage.Choices();
        cmbCurrentLanguage.SelectedValueBinding = new ReflectionBinding(nameof(DesktopLiveLanguage.Choice.Key));
        cmbCurrentLanguage.ItemTemplate = DesktopLiveLanguage.ChoiceTemplate;
        cmbCurrentLanguage.SelectedValue = ViewModel.CurrentLanguage;
        cmbCurrentLanguage.SelectionChanged += (_, _) =>
        {
            if (cmbCurrentLanguage.SelectedValue is not string selected || selected == ViewModel.CurrentLanguage) return;
            ViewModel.CurrentLanguage = selected;
            GlassAppearance.UseScenes(cmbCurrentTheme);
            cmbCurrentTheme.SelectedValue = ThemeSettingViewModel.ReadScene();
        };

        var flyout = (Flyout)chooserButton.Flyout!;
        flyout.Opening += (_, _) =>
        {
            GlassAppearance.UseScenes(cmbCurrentTheme);
            cmbCurrentTheme.SelectedValue = ThemeSettingViewModel.ReadScene();
            _chooserOwner = TopLevel.GetTopLevel(this);
            if (_chooserOwner is null) return;
            UpdateChooserSize(_chooserOwner.Bounds.Size);
            _chooserOwner.SizeChanged += ResizeOpenChooser;
        };
        flyout.Closed += (_, _) =>
        {
            if (_chooserOwner is not null) _chooserOwner.SizeChanged -= ResizeOpenChooser;
            _chooserOwner = null;
        };


        this.WhenActivated(disposables =>
        {
            this.Bind(ViewModel, vm => vm.CurrentFontSize, v => v.cmbCurrentFontSize.SelectedItem).DisposeWith(disposables);
        });
    }

    private void ResizeOpenChooser(object? sender, SizeChangedEventArgs e) => UpdateChooserSize(e.NewSize);

    private void UpdateChooserSize(Size bounds)
    {
        chooserViewport.Width = Math.Clamp(bounds.Width - 48, 120, 294);
        chooserViewport.MaxHeight = Math.Clamp(bounds.Height - 80, 120, 270);
        var dropdownHeight = Math.Clamp(bounds.Height * 0.42, 84, 192);
        cmbCurrentTheme.MaxDropDownHeight = dropdownHeight;
        cmbCurrentFontSize.MaxDropDownHeight = dropdownHeight;
        cmbCurrentLanguage.MaxDropDownHeight = dropdownHeight;
    }
}
