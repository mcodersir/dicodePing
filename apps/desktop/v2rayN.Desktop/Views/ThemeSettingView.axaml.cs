using Avalonia.VisualTree;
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

        cmbCurrentTheme.ItemsSource = Utils.GetEnumNames<ETheme>();
        cmbCurrentFontSize.ItemsSource = Enumerable.Range(Global.MinFontSize, Global.MinFontSizeCount).ToList();
        cmbCurrentLanguage.ItemsSource = Global.Languages;

        var flyout = (Flyout)chooserButton.Flyout!;
        flyout.Opening += (_, _) =>
        {
            flyout.FlyoutPresenterClasses.Set("DicodeThemeGlass", GlassAppearance.IsEnabled);
            chooserViewport.FlowDirection = FlowDirection;
            _chooserOwner = TopLevel.GetTopLevel(this);
            if (_chooserOwner is null) return;
            UpdateChooserSize(_chooserOwner.Bounds.Size);
            _chooserOwner.SizeChanged += ResizeOpenChooser;
        };
        flyout.Opened += (_, _) =>
        {
            chooserViewport.GetVisualAncestors().OfType<FlyoutPresenter>().FirstOrDefault()?
                .Classes.Set("DicodeThemeGlass", GlassAppearance.IsEnabled);
        };
        flyout.Closed += (_, _) =>
        {
            if (_chooserOwner is not null) _chooserOwner.SizeChanged -= ResizeOpenChooser;
            _chooserOwner = null;
        };


        this.WhenActivated(disposables =>
        {
            this.Bind(ViewModel, vm => vm.CurrentTheme, v => v.cmbCurrentTheme.SelectedItem).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CurrentFontSize, v => v.cmbCurrentFontSize.SelectedItem).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CurrentLanguage, v => v.cmbCurrentLanguage.SelectedItem).DisposeWith(disposables);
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
