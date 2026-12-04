using v2rayN.Desktop.Base;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class AddGroupServerWindow : WindowBase<AddGroupServerViewModel>
{
    private bool _chainWizard;
    private int _chainStep;

    public AddGroupServerWindow()
    {
        InitializeComponent();

        Loaded += Window_Loaded;
        btnCancel.Click += (s, e) => Close();
        btnChainBack.Content = ChainText("مرحلهٔ قبل", "Back");
        btnChainNext.Content = ChainText("ادامه", "Next");
        btnChainAdd.Content = ChainText("افزودن سرور", "Add server");
        btnChainUp.Content = ChainText("بالا", "Move up");
        btnChainDown.Content = ChainText("پایین", "Move down");
        btnChainRemove.Content = ChainText("حذف", "Remove");
        btnChainBack.Click += (_, _) => SetChainStep(_chainStep - 1);
        btnChainNext.Click += (_, _) => AdvanceChain();
        SizeChanged += (_, e) => { if (_chainWizard) FitChainGrid(e.NewSize.Width); };
        lstChild.SelectionChanged += LstChild_SelectionChanged;
        tabControl.SelectionChanged += TabControl_SelectionChanged;

        cmbCoreType.ItemsSource = Global.CoreTypes;
        cmbPolicyGroupType.ItemsSource = new List<string>
        {
            ResUI.TbLeastPing,
            ResUI.TbFallback,
            ResUI.TbRandom,
            ResUI.TbRoundRobin,
            ResUI.TbLeastLoad,
        };
        cmbFilter.ItemsSource = Global.PolicyGroupDefaultFilterList;

        this.WhenActivated(disposables =>
        {
            DesktopLiveLanguage.WatchCaptions(this, () => RefreshTitle(ViewModel?.SelectedSource)).DisposeWith(disposables);
            this.WhenAnyValue(v => v.ViewModel.SelectedSource)
                .KeepNotNull()
                .Subscribe(InitializeData)
                .DisposeWith(disposables);

            this.Bind(ViewModel, vm => vm.SelectedSource.Remarks, v => v.txtRemarks.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.CoreType, v => v.cmbCoreType.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.PolicyGroupType, v => v.cmbPolicyGroupType.SelectedValue).DisposeWith(disposables);
            //this.OneWayBind(ViewModel, vm => vm.SubItems, v => v.cmbSubChildItems.ItemsSource).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSubItem, v => v.cmbSubChildItems.SelectedItem).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Filter, v => v.cmbFilter.Text).DisposeWith(disposables);

            this.Bind(ViewModel, vm => vm.SelectedChild, v => v.lstChild.SelectedItem).DisposeWith(disposables);

            this.BindCommand(ViewModel, vm => vm.AddCmd, v => v.menuAddChildServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RemoveCmd, v => v.menuRemoveChildServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveTopCmd, v => v.menuMoveTop).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveUpCmd, v => v.menuMoveUp).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveDownCmd, v => v.menuMoveDown).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveBottomCmd, v => v.menuMoveBottom).DisposeWith(disposables);

            this.BindCommand(ViewModel, vm => vm.SaveCmd, v => v.btnSave).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddCmd, v => v.btnChainAdd).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RemoveCmd, v => v.btnChainRemove).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveUpCmd, v => v.btnChainUp).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveDownCmd, v => v.btnChainDown).DisposeWith(disposables);
        });

        // Context menu actions that require custom logic (Add, SelectAll)
        menuSelectAllChild.Click += (s, e) => lstChild.SelectAll();

        // Keyboard shortcuts when focus is within grid
        AddHandler(KeyDownEvent, AddGroupServerWindow_KeyDown, RoutingStrategies.Tunnel);
        lstChild.LoadingRow += LstChild_LoadingRow;
    }

    private void RefreshTitle(ProfileItem? profileItem) =>
        Title = profileItem?.ConfigType switch
        {
            EConfigType.PolicyGroup => ResUI.TbConfigTypePolicyGroup,
            EConfigType.ProxyChain => ResUI.TbConfigTypeProxyChain,
            _ => ResUI.menuServers,
        };

    private void InitializeData(ProfileItem profileItem)
    {
        RefreshTitle(profileItem);
        switch (profileItem.ConfigType)
        {
            case EConfigType.ProxyChain:
                ConfigureChainWizard();
                break;
        }
    }

    private static string ChainText(string fa, string en) =>
        (ResUI.Culture ?? System.Globalization.CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "fa" ? fa : en;

    private void ConfigureChainWizard()
    {
        if (_chainWizard)
            return;
        _chainWizard = true;
        MinWidth = 340;
        MinHeight = 430;
        editorLayout.Margin = new Thickness(14);
        chainIntro.IsVisible = chainHopActions.IsVisible = true;
        gridPolicyGroup.IsVisible = groupHeading.IsVisible = false;
        profileFields.ColumnDefinitions = new ColumnDefinitions("*");
        profileFields.RowSpacing = 6;
        foreach (var control in new Control[] { remarksLabel, txtRemarks, coreLabel, cmbCoreType })
            Grid.SetColumn(control, 0);
        Grid.SetRow(remarksLabel, 0);
        Grid.SetRow(txtRemarks, 1);
        Grid.SetRow(coreLabel, 2);
        Grid.SetRow(cmbCoreType, 3);
        txtRemarks.Width = cmbCoreType.Width = double.NaN;
        txtRemarks.HorizontalAlignment = cmbCoreType.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        tabControl.Items.RemoveAt(0);
        tabControl.Classes.Add("ProxyChainWizard");
        btnSave.Content = ChainText("ذخیرهٔ زنجیره", "Save chain");
        FitChainGrid(Bounds.Width > 0 ? Bounds.Width : Width);
        SetChainStep(0);
    }

    private void FitChainGrid(double width)
    {
        foreach (var grid in new[] { lstChild, lstPreviewChild })
        {
            grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
            grid.Columns[0].Width = new DataGridLength(88);
            grid.Columns[1].Width = new DataGridLength(1, DataGridLengthUnitType.Star);
            for (var index = 2; index < grid.Columns.Count; index++)
                grid.Columns[index].IsVisible = width >= (index <= 3 ? 610 : 780);
        }
    }

    private void AdvanceChain()
    {
        if (_chainStep == 0 && string.IsNullOrWhiteSpace(txtRemarks.Text))
        {
            chainStepDescription.Text = ChainText("برای ادامه، یک اسم برای زنجیره بنویسید.", "Give the chain a name to continue.");
            txtRemarks.Focus();
            return;
        }
        if (_chainStep == 1 && (ViewModel is null || ViewModel.ChildItemsObs.Count == 0))
        {
            chainStepDescription.Text = ChainText("برای ادامه، حداقل یک سرور اضافه کنید. یک زنجیرهٔ چندمرحله‌ای دو سرور یا بیشتر دارد.",
                "Add at least one server to continue. A multi-hop chain uses two or more.");
            btnChainAdd.Focus();
            return;
        }
        SetChainStep(_chainStep + 1);
    }

    private void SetChainStep(int step)
    {
        _chainStep = Math.Clamp(step, 0, 2);
        profileFields.IsVisible = _chainStep == 0;
        tabControl.IsVisible = _chainStep != 0;
        btnChainBack.IsVisible = _chainStep > 0;
        btnChainNext.IsVisible = _chainStep < 2;
        btnSave.IsVisible = btnSave.IsDefault = _chainStep == 2;
        chainStepLabel.Text = ChainText($"مرحلهٔ {_chainStep + 1} از ۳", $"Step {_chainStep + 1} of 3");
        switch (_chainStep)
        {
            case 0:
                chainStepTitle.Text = ChainText("زنجیره چیست؟", "What is a proxy chain?");
                chainStepDescription.Text = ChainText("به‌جای اتصال مستقیم به یک سرور، ترافیک از چند سرور به‌ترتیب عبور می‌کند. این برای جداکردن سرور ورودی از خروجی مفید است، اما ممکن است سرعت کمتر شود. برای شروع یک نام انتخاب کنید.",
                    "Instead of using one server directly, traffic passes through your servers in order. This can separate the entry from the exit, but may be slower. Start by naming the chain.");
                break;
            case 1:
                tabControl.SelectedIndex = 0;
                chainStepTitle.Text = ChainText("سرورها و ترتیب عبور", "Choose and order the servers");
                chainStepDescription.Text = ChainText("سرور اول ورودی است و سرور آخر خروجی اینترنت. برای تغییر ترتیب، یک ردیف انتخاب کنید و بالا یا پایین را بزنید.",
                    "The first server is your entry and the last is your internet exit. Select a row and use Move up or Move down to change the order.");
                break;
            default:
                tabControl.SelectedIndex = 1;
                chainStepTitle.Text = ChainText("مرور و ذخیره", "Review and save");
                chainStepDescription.Text = ChainText("ترتیب مسیر را در پیش‌نمایش ببینید. پس از ذخیره، زنجیره مانند یک پروفایل در فهرست ظاهر می‌شود. ذخیره، خودش اتصال را تغییر نمی‌دهد.",
                    "Check the path in the preview. Saving puts the chain in your profile list; it doesn't change your current connection.");
                break;
        }
    }

    private void LstChild_LoadingRow(object? sender, DataGridRowEventArgs e)
    {
        e.Row.Header = $" {e.Row.Index + 1}";
    }

    private void Window_Loaded(object? sender, RoutedEventArgs e)
    {
        txtRemarks.Focus();
    }

    private void AddGroupServerWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!lstChild.IsKeyboardFocusWithin)
        {
            return;
        }

        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            if (e.Key == Key.A)
            {
                lstChild.SelectAll();
                e.Handled = true;
            }
        }
        else
        {
            switch (e.Key)
            {
                case Key.T:
                    ViewModel?.MoveServer(EMove.Top);
                    e.Handled = true;
                    break;

                case Key.U:
                    ViewModel?.MoveServer(EMove.Up);
                    e.Handled = true;
                    break;

                case Key.D:
                    ViewModel?.MoveServer(EMove.Down);
                    e.Handled = true;
                    break;

                case Key.B:
                    ViewModel?.MoveServer(EMove.Bottom);
                    e.Handled = true;
                    break;

                case Key.Delete:
                case Key.Back:
                    ViewModel?.ChildRemoveAsync();
                    e.Handled = true;
                    break;
            }
        }
    }

    private void LstChild_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ViewModel != null)
        {
            ViewModel.SelectedChildren = lstChild.SelectedItems.Cast<ProfileItem>().ToList();
        }
    }

    private async void TabControl_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.Source is not TabControl tc)
            {
                return;
            }
            if (!(tc.SelectedIndex == tc.Items.Count - 1 && tc.Items.Count > 0))
            {
                return;
            }
            if (ViewModel == null)
            {
                return;
            }

            await ViewModel.UpdatePreviewList();
        }
        catch
        {
            // ignored
        }
    }
}
