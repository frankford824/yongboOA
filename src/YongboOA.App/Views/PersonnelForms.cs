using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using YongboOA.App.Controls;
using YongboOA.Core.Api;

namespace YongboOA.App.Views;
public sealed partial class PersonnelView
{
    private static readonly Dictionary<string, string> ChangeNames = new()
    {
        ["hire"] = "入职",
        ["rehire"] = "返聘",
        ["confirm"] = "转正",
        ["leave_plan"] = "待离职",
        ["leave"] = "离职",
        ["salary_change"] = "调薪记录",
        ["shop_transfer"] = "调店",
        ["handover"] = "店铺交接",
        ["shop_received"] = "接收店铺",
        ["transfer"] = "组织调动",
        ["transfer_requested"] = "发起组织调动",
        ["transfer_observed"] = "核实组织调动",
        ["transfer_unchanged"] = "组织归属未变化",
        ["hire_profile"] = "登记入职日期",
        ["roles"] = "角色变动",
        ["job_change"] = "岗位调整",
        ["level_change"] = "职级变动",
        ["manager_change"] = "直属主管变更",
        ["account_disabled"] = "账号停用",
        ["account_disable_requested"] = "申请停用",
        ["account_disabled_observed"] = "核实停用"
    };

    /// <summary>零 bug 主题锁定下拉选择器：彻底替代 WinUI 3 ContentDialog 内容易出现背景错位/选中文字消失的 ComboBox。</summary>
    private sealed class ThemedSelect
    {
        private readonly PersonnelView owner;
        private readonly string placeholder;
        private readonly bool searchable;
        private readonly bool compact;
        private readonly Button trigger;
        private readonly TextBlock valueText;
        private readonly Flyout flyout;
        private readonly StackPanel listPanel = new() { Spacing = 2 };
        private readonly TextBox? filterBox;
        private List<KeyValuePair<string, string>> options = [];

        public FrameworkElement View => trigger;
        public string SelectedKey { get; private set; } = "";
        public string SelectedLabel => options.FirstOrDefault(x => x.Key == SelectedKey).Value ?? "";
        public bool HasSelection => options.Any(x => x.Key == SelectedKey);
        public event Action<string>? SelectionChanged;

        public ThemedSelect(PersonnelView parent, string hint, bool searchable = false, bool compact = false)
        {
            owner = parent;
            placeholder = hint;
            this.searchable = searchable;
            this.compact = compact;
            var p = parent.P;

            valueText = new TextBlock
            {
                Text = hint,
                FontSize = parent.S(compact ? 12 : 13),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            var chevron = new TextBlock
            {
                Text = "▾",
                FontSize = parent.S(11),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            };

            var content = new Grid { ColumnSpacing = 6 };
            content.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            content.Children.Add(valueText);
            Grid.SetColumn(chevron, 1);
            content.Children.Add(chevron);

            trigger = new Button
            {
                Content = content,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(compact ? 9 : 11, compact ? 5 : 7, compact ? 8 : 10, compact ? 5 : 7),
                MinHeight = compact ? 30 : 34,
                CornerRadius = new CornerRadius(6),
                Background = p.IsDark ? UiHelpers.Brush(14, 255, 255, 255) : UiHelpers.Brush(p.Card),
                BorderBrush = UiHelpers.Brush(p.LineStrong),
                BorderThickness = new Thickness(1)
            };
            trigger.Resources["ButtonBackgroundPointerOver"] = p.IsDark ? UiHelpers.Brush(22, 255, 255, 255) : UiHelpers.Brush(10, 0, 0, 0);
            trigger.Resources["ButtonBackgroundPressed"] = p.IsDark ? UiHelpers.Brush(28, 255, 255, 255) : UiHelpers.Brush(16, 0, 0, 0);
            trigger.Resources["ButtonBorderBrushPointerOver"] = UiHelpers.Brush(p.LineStrong);
            trigger.Resources["ButtonBorderBrushPressed"] = UiHelpers.Brush(p.Accent);

            var popupBody = new StackPanel { Spacing = 6, MinWidth = compact ? 156 : 260 };
            if (searchable)
            {
                filterBox = new TextBox
                {
                    PlaceholderText = "输入关键词筛选…",
                    FontSize = parent.S(12.5)
                };
                filterBox.TextChanged += (_, _) => RebuildItems(filterBox.Text.Trim());
                popupBody.Children.Add(filterBox);
            }
            var scroller = new ScrollViewer
            {
                Content = listPanel,
                MaxHeight = 260,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            popupBody.Children.Add(scroller);

            var flyoutHost = new Grid
            {
                RequestedTheme = p.IsDark ? ElementTheme.Dark : ElementTheme.Light,
                Children = { popupBody }
            };

            flyout = new Flyout
            {
                Content = flyoutHost,
                Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
                FlyoutPresenterStyle = UiHelpers.BuildFlyoutPresenterStyle(p, 6)
            };
            flyout.Opening += (_, _) =>
            {
                if (filterBox != null) filterBox.Text = "";
                RebuildItems("");
            };
            trigger.Flyout = flyout;
        }

        public void SetOptions(IEnumerable<KeyValuePair<string, string>> entries, string? selectedKey = null)
        {
            options = entries.ToList();
            if (selectedKey != null)
                SelectedKey = options.Any(x => x.Key == selectedKey) ? selectedKey : "";
            else if (!options.Any(x => x.Key == SelectedKey))
                SelectedKey = "";
            SyncTriggerText();
        }

        public void SetSelectedKey(string key)
        {
            SelectedKey = options.Any(x => x.Key == key) ? key : "";
            SyncTriggerText();
        }

        private void SyncTriggerText()
        {
            var p = owner.P;
            var match = options.FirstOrDefault(x => x.Key == SelectedKey);
            bool hasMatch = !string.IsNullOrEmpty(match.Value);
            valueText.Text = hasMatch ? match.Value : placeholder;
            valueText.Foreground = UiHelpers.Brush(hasMatch ? p.Fg : p.Muted);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(trigger, valueText.Text);
        }

        private void RebuildItems(string query)
        {
            var p = owner.P;
            listPanel.Children.Clear();
            var filtered = string.IsNullOrWhiteSpace(query)
                ? options
                : options.Where(x => x.Value.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

            if (filtered.Count == 0)
            {
                var empty = owner.Text("无匹配选项", 12, false, true);
                empty.Padding = new Thickness(10, 8, 10, 8);
                listPanel.Children.Add(empty);
                return;
            }

            foreach (var (key, label) in filtered)
            {
                bool on = key == SelectedKey;
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

                var tb = new TextBlock
                {
                    Text = label,
                    FontSize = owner.S(12.5),
                    FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = UiHelpers.Brush(on ? p.AccentFg : p.Fg),
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(tb);

                if (on)
                {
                    var check = new TextBlock
                    {
                        Text = "✓",
                        FontSize = owner.S(12),
                        FontWeight = FontWeights.Bold,
                        Foreground = UiHelpers.Brush(p.Accent),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(check, 1);
                    row.Children.Add(check);
                }

                var itemBtn = new Button
                {
                    Content = row,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(10, 6, 10, 6),
                    MinHeight = 30,
                    CornerRadius = new CornerRadius(6),
                    Background = on ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
                    BorderBrush = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0)
                };
                owner.ApplyFlatRowHoverResources(itemBtn, on);
                var capKey = key;
                itemBtn.Click += (_, _) =>
                {
                    SelectedKey = capKey;
                    SyncTriggerText();
                    flyout.Hide();
                    SelectionChanged?.Invoke(capKey);
                };
                listPanel.Children.Add(itemBtn);
            }
        }
    }

    /// <summary>单行分段选项条：适合 2–4 个固定选项，一次点击即选中，无弹窗遮挡。</summary>
    private sealed class SegmentedSelect
    {
        private readonly PersonnelView owner;
        private readonly List<KeyValuePair<string, string>> options;
        private readonly Border host;
        public FrameworkElement View => host;
        public string SelectedKey { get; private set; }
        public event Action<string>? SelectionChanged;

        public SegmentedSelect(PersonnelView parent, IEnumerable<KeyValuePair<string, string>> entries, string initialKey)
        {
            owner = parent;
            options = entries.ToList();
            SelectedKey = options.Any(x => x.Key == initialKey) ? initialKey : (options.FirstOrDefault().Key ?? "");
            var p = parent.P;
            host = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(3),
                Background = p.IsDark ? UiHelpers.Brush(12, 255, 255, 255) : UiHelpers.Brush(10, 0, 0, 0),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1)
            };
            Render();
        }

        private void Render()
        {
            var p = owner.P;
            var grid = new Grid { ColumnSpacing = 3 };
            for (int i = 0; i < options.Count; i++)
                grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

            for (int i = 0; i < options.Count; i++)
            {
                var (key, label) = options[i];
                bool on = key == SelectedKey;
                var btn = new Button
                {
                    Content = new TextBlock
                    {
                        Text = label,
                        FontSize = owner.S(12.5),
                        FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = UiHelpers.Brush(on ? p.AccentFg : p.Sub),
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 5, 8, 5),
                    MinHeight = 29,
                    CornerRadius = new CornerRadius(6),
                    Background = on ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
                    BorderBrush = on ? UiHelpers.Brush(p.AccentLine) : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(on ? 1 : 0)
                };
                owner.ApplyFlatRowHoverResources(btn, on);
                var cap = key;
                btn.Click += (_, _) =>
                {
                    if (SelectedKey == cap) return;
                    SelectedKey = cap;
                    Render();
                    SelectionChanged?.Invoke(cap);
                };
                Grid.SetColumn(btn, i);
                grid.Children.Add(btn);
            }
            host.Child = grid;
        }
    }

    private StackPanel Labeled(string label, FrameworkElement control)
    {
        var box = Stack(4);
        box.Children.Add(Text(label, 12.5, true));
        box.Children.Add(control);
        return box;
    }

    private static Grid TwoCol(FrameworkElement left, FrameworkElement right, double gap = 12)
    {
        var g = new Grid { ColumnSpacing = gap };
        g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        g.Children.Add(left);
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        return g;
    }

    private static Grid ThreeCol(FrameworkElement a, FrameworkElement b, FrameworkElement c, double gap = 10)
    {
        var g = new Grid { ColumnSpacing = gap };
        for (int i = 0; i < 3; i++)
            g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        g.Children.Add(a);
        Grid.SetColumn(b, 1);
        g.Children.Add(b);
        Grid.SetColumn(c, 2);
        g.Children.Add(c);
        return g;
    }

    private async void Run(Func<Task> operation, string? pendingMessage = null)
    {
        if (!Manager || busy)
            return;
        SetBusy(true, pendingMessage);
        notice.Text = "";
        try
        {
            await operation();
        }
        catch (OperationCanceledException) when (!Current)
        {
        }
        catch (YongboApiException e) when (e.IsConflict)
        {
            if (Current)
            {
                notice.Text = e.UserFriendlyMessage + "。请核对最新记录后重新办理。";
                await RefreshAfter();
            }
        }
        catch (Exception e)
        {
            if (Current)
                notice.Text = Message(e);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RefreshAfter()
    {
        if (!Current)
            return;
        allRosterCache = null;
        shopDirectoryLoaded = false;
        var personId = store.SelectedPersonId;
        await Task.WhenAll(
            LoadOrganizations(),
            leftMode == "shop" ? LoadShopMembersView() : LoadRoster(),
            personId.HasValue ? LoadPerson(personId.Value) : Task.CompletedTask);
    }

    private async Task Saved(string message)
    {
        if (!Current)
            return;
        notice.Text = message;
        readbackReceipt = message;
        try
        {
            await RefreshAfter();
        }
        finally
        {
            readbackReceipt = null;
        }
    }

    private TextBox MakeInput(string label, string? value = "", int length = 128, string? placeholder = null) => new()
    {
        Header = label,
        Text = value ?? "",
        PlaceholderText = placeholder ?? "",
        MaxLength = length,
        FontSize = S(13)
    };

    private TextBox Field(StackPanel form, string label, string? value = "", int length = 128)
    {
        var input = MakeInput(label, value, length);
        form.Children.Add(input);
        return input;
    }

    private CalendarDatePicker MakeDayInput(string label, string? value, bool pastOnly = false, bool futureOnly = false)
    {
        var picker = new CalendarDatePicker
        {
            Header = label,
            PlaceholderText = "选择日期",
            FontSize = S(13),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var today = DateTimeOffset.ParseExact(Today, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        picker.MinDate = pastOnly ? new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero) : futureOnly ? today : today.AddYears(-100);
        picker.MaxDate = pastOnly ? today : today.AddYears(30);
        if (DateTimeOffset.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            if (date < picker.MinDate) picker.MinDate = date;
            if (date > picker.MaxDate) picker.MaxDate = date;
            picker.Date = date;
        }
        return picker;
    }

    private CalendarDatePicker DayInput(StackPanel form, string label, string? value, bool pastOnly = false, bool futureOnly = false)
    {
        var picker = MakeDayInput(label, value, pastOnly, futureOnly);
        form.Children.Add(picker);
        return picker;
    }

    private static string DayText(CalendarDatePicker picker) => picker.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    private static string? CheckDay(string day, bool allowBlank = false)
    {
        if (allowBlank && day.Length == 0)
            return null;
        return DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? null : "日期应为 yyyy-MM-dd。";
    }

    private async Task<bool> Form(
        string title,
        StackPanel form,
        string submit,
        Func<string?>? validate = null,
        Func<Task>? onSubmit = null,
        bool readOnly = false,
        bool danger = false,
        double minWidth = 440)
    {
        if (!Manager)
            return false;

        var p = P;
        form.MinWidth = minWidth;
        form.Padding = new Thickness(0, 2, 4, 2);

        var error = new TextBlock
        {
            Text = "",
            FontSize = S(12.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Bad),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        void SetError(string? msg)
        {
            error.Text = msg ?? "";
            error.Visibility = string.IsNullOrWhiteSpace(msg) ? Visibility.Collapsed : Visibility.Visible;
        }
        form.Children.Add(error);

        var size = minWidth >= 540 ? DialogSize.Wide : minWidth <= 380 ? DialogSize.Compact : DialogSize.Standard;
        var box = YongboDialog.Create(
            p,
            XamlRoot,
            title,
            form,
            size: size,
            primaryText: readOnly ? null : submit,
            closeText: readOnly ? submit : "取消",
            primaryDanger: danger,
            scrollable: true);
        box.DefaultButton = ContentDialogButton.None;

        Exception? problemOnSubmit = null;
        box.PrimaryButtonClick += async (_, e) =>
        {
            var problem = validate?.Invoke();
            if (problem != null)
            {
                e.Cancel = true;
                SetError(problem);
                return;
            }

            if (onSubmit == null)
                return;
            var deferral = e.GetDeferral();
            box.IsPrimaryButtonEnabled = false;
            SetError("");
            try
            {
                if (Manager)
                    await onSubmit();
                else
                    throw new OperationCanceledException();
            }
            catch (YongboApiException ex) when ((int)ex.StatusCode is 400 or 422)
            {
                e.Cancel = true;
                SetError(ex.UserFriendlyMessage);
            }
            catch (Exception ex)
            {
                problemOnSubmit = ex;
            }
            finally
            {
                box.IsPrimaryButtonEnabled = true;
                deferral.Complete();
            }
        };

        HideBusyIndicatorWhileDialogOpen();
        dialog = box;
        try
        {
            var result = await box.ShowAsync();
            if (problemOnSubmit != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(problemOnSubmit).Throw();
            return !readOnly && result == ContentDialogResult.Primary && Manager;
        }
        finally
        {
            if (ReferenceEquals(dialog, box))
                dialog = null;
        }
    }

    private Task<bool> Confirm(string title, string explanation, string verb, bool danger = false)
    {
        var p = Stack();
        p.Children.Add(Text(explanation, 13.5));
        return Form(title, p, verb, danger: danger, minWidth: 380);
    }

    /// <summary>直觉式内联选人器：输入查找后直接内联展示可点击候选清单，彻底告别空 ComboBox 二次点击。</summary>
    private sealed class PersonPicker
    {
        public StackPanel View { get; } = Stack(6);

        private readonly PersonnelView parent;
        private readonly bool allowDefault;
        private readonly Border selectedBadge;
        private readonly TextBlock selectedLabel;
        private readonly Button? resetDefaultBtn;
        private readonly Border resultsBox;
        private readonly StackPanel resultsList = new() { Spacing = 2 };
        private readonly TextBlock status;
        private int sequence;

        public long Id { get; private set; }
        public string Caption { get; private set; } = "";
        public bool Selected { get; private set; }

        public PersonPicker(PersonnelView parent, string label, long exclude, bool allowDefault, long initial = 0, string? initialName = null)
        {
            this.parent = parent;
            this.allowDefault = allowDefault;
            var p = parent.P;

            var headerRow = new Grid { ColumnSpacing = 8 };
            headerRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            headerRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            headerRow.Children.Add(parent.Text(label, 12.5, true));

            if (allowDefault)
            {
                resetDefaultBtn = UiHelpers.GhostButton("沿用组织默认", p, parent.S(11.5), () => Select(0, "沿用组织默认负责人"));
                resetDefaultBtn.Padding = new Thickness(6, 1, 6, 1);
                resetDefaultBtn.MinHeight = 22;
                Grid.SetColumn(resetDefaultBtn, 1);
                headerRow.Children.Add(resetDefaultBtn);
            }
            View.Children.Add(headerRow);

            // 当前已选展示条
            selectedLabel = new TextBlock
            {
                FontSize = parent.S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            selectedBadge = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 6, 10, 6),
                Background = p.IsDark ? UiHelpers.Brush(14, 255, 255, 255) : UiHelpers.Brush(10, 0, 0, 0),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                Child = selectedLabel
            };
            View.Children.Add(selectedBadge);

            // 搜索栏
            var search = new TextBox
            {
                PlaceholderText = "输入姓名或工号，回车或点击查找",
                FontSize = parent.S(12.5),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var bar = new Grid { ColumnSpacing = 6 };
            bar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            bar.Children.Add(search);

            status = parent.Text("", 11.5, false, true);
            status.Visibility = Visibility.Collapsed;
            void SetStatus(string msg, bool isError = false)
            {
                status.Text = msg;
                status.Foreground = UiHelpers.Brush(isError ? parent.P.Bad : parent.P.Muted);
                status.Visibility = string.IsNullOrWhiteSpace(msg) ? Visibility.Collapsed : Visibility.Visible;
            }

            resultsBox = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(4),
                Background = UiHelpers.Brush(p.Feed),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed,
                Child = new ScrollViewer
                {
                    Content = resultsList,
                    MaxHeight = 144,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                }
            };

            if (initial > 0)
                Select(initial, Show(initialName));
            else if (allowDefault)
                Select(0, "沿用组织默认负责人");
            else
                SetUnselected();

            async void Find()
            {
                int ticket = ++sequence;
                SetStatus("正在查询匹配人员…");
                resultsBox.Visibility = Visibility.Collapsed;
                try
                {
                    var page = await parent.Api.GetRosterAsync(new RosterQuery(Search: search.Text.Trim(), AccountStatus: "active", Size: 20), parent.lifetime.Token);
                    if (!parent.Current || ticket != sequence)
                        return;
                    parent.store.RememberRoster(page.Items);
                    var candidates = page.Items.Where(x => x.Id != exclude).ToList();
                    resultsList.Children.Clear();
                    foreach (var cand in candidates)
                    {
                        bool on = Selected && Id == cand.Id;
                        var btn = new Button
                        {
                            Content = new TextBlock
                            {
                                Text = cand.PickerLabel,
                                FontSize = parent.S(12.5),
                                Foreground = UiHelpers.Brush(on ? parent.P.AccentFg : parent.P.Fg),
                                TextTrimming = TextTrimming.CharacterEllipsis
                            },
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            HorizontalContentAlignment = HorizontalAlignment.Left,
                            Padding = new Thickness(9, 5, 9, 5),
                            MinHeight = 28,
                            CornerRadius = new CornerRadius(5),
                            Background = on ? UiHelpers.Brush(parent.P.AccentSoft) : new SolidColorBrush(Colors.Transparent),
                            BorderBrush = new SolidColorBrush(Colors.Transparent),
                            BorderThickness = new Thickness(0)
                        };
                        parent.ApplyFlatRowHoverResources(btn, on);
                        var cap = cand;
                        btn.Click += (_, _) =>
                        {
                            Select(cap.Id, cap.PickerLabel);
                            resultsBox.Visibility = Visibility.Collapsed;
                            SetStatus("");
                        };
                        resultsList.Children.Add(btn);
                    }

                    if (candidates.Count == 0)
                    {
                        SetStatus("未找到匹配的在职人员");
                    }
                    else
                    {
                        resultsBox.Visibility = Visibility.Visible;
                        SetStatus(page.Total > 20 ? "仅列前 20 人，可输入工号缩小范围。" : $"找到 {candidates.Count} 人，点击即可选定。");
                    }
                }
                catch (Exception e)
                {
                    if (parent.Current && ticket == sequence)
                        SetStatus(Message(e), isError: true);
                }
            }

            search.KeyDown += (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter)
                {
                    e.Handled = true;
                    Find();
                }
            };
            var findBtn = parent.ActionButton("查找", Find);
            findBtn.MinHeight = 32;
            Grid.SetColumn(findBtn, 1);
            bar.Children.Add(findBtn);

            View.Children.Add(bar);
            View.Children.Add(resultsBox);
            View.Children.Add(status);
        }

        private void Select(long id, string caption)
        {
            Id = id;
            Caption = caption;
            Selected = true;
            selectedLabel.Text = "已选：" + caption;
            selectedLabel.Foreground = UiHelpers.Brush(parent.P.Fg);
            selectedBadge.BorderBrush = UiHelpers.Brush(id > 0 ? parent.P.AccentLine : parent.P.Line);
            if (resetDefaultBtn != null)
                resetDefaultBtn.Visibility = id > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SetUnselected()
        {
            Id = 0;
            Caption = "";
            Selected = false;
            selectedLabel.Text = "尚未选定人员（请在下方搜索并点击选定）";
            selectedLabel.Foreground = UiHelpers.Brush(parent.P.Muted);
            selectedBadge.BorderBrush = UiHelpers.Brush(parent.P.Line);
        }
    }

    // 紧凑 2 列编辑档案弹窗：零纵向溢出、分段选择用工类型、无崩溃下拉框、无多余 Expander
    private async Task Profile(OaPersonDto p)
    {
        var f = Stack(12);
        var title = MakeInput("岗位", p.JobTitle, 100, "例如：天猫运营专员");
        var level = MakeInput("职级", p.JobLevel, 100, "例如：P5");
        f.Children.Add(TwoCol(title, level));

        var employment = new SegmentedSelect(this, new Dictionary<string, string> { { "", "未设置" } }.Concat(Employment), p.EmploymentType ?? "");
        f.Children.Add(Labeled("用工类型", employment.View));

        var center = MakeInput("成本中心", p.CostCenter, 100, "例如：运营部");
        var joined = MakeDayInput("入职日期", p.Joined, pastOnly: true);
        f.Children.Add(TwoCol(center, joined));

        var manager = new PersonPicker(this, "直属主管", p.Id, true, p.ManagerOverrideId, p.ManagerName);
        f.Children.Add(manager.View);

        var due = DayInput(f, "岗位、职级或主管变更生效日", Today, pastOnly: true);

        // 紧急联系人直接 3 列紧凑排布，不再塞进展开后会撑爆弹窗的 Expander
        var cn = MakeInput("姓名", p.EmergencyContact?.Name, 64);
        var rel = MakeInput("关系", p.EmergencyContact?.Relationship, 32);
        var tel = MakeInput("联系电话", p.EmergencyContact?.Phone, 32);
        f.Children.Add(Labeled("紧急联系人（选填）", ThreeCol(cn, rel, tel)));

        bool Changed() => title.Text != (p.JobTitle ?? "") || level.Text != (p.JobLevel ?? "") || manager.Id != p.ManagerOverrideId;
        string? Validate()
        {
            if (!manager.Selected)
                return "请选择主管或沿用组织默认。";
            if ((cn.Text.Length > 0) != (tel.Text.Length > 0))
                return "紧急联系人姓名与电话须同时填写。";
            return CheckDay(DayText(joined), true) ?? (Changed() ? CheckDay(DayText(due)) : null);
        }

        async Task SaveProfile()
        {
            var contact = new EmergencyContact(cn.Text.Trim(), rel.Text.Trim(), tel.Text.Trim());
            await Api.Profile(p, manager.Id, DayText(joined), title.Text.Trim(), level.Text.Trim(), center.Text.Trim(), employment.SelectedKey, Changed() ? DayText(due) : null, contact == (p.EmergencyContact ?? new("", "", "")) ? null : contact, lifetime.Token);
        }

        if (!await Form("编辑档案 · " + p.Name, f, "保存档案", Validate, SaveProfile, minWidth: 500))
            return;
        SetBusy(true, "正在同步最新档案…");
        await Saved("档案已保存。");
    }

    private async Task OrgManager(OrgNode n)
    {
        var f = Stack(10);
        f.Children.Add(Text("当前默认负责人：" + Show(n.ManagerName), 13, false, true));
        var picker = new PersonPicker(this, "指定新负责人", 0, true, n.ManagerId, n.ManagerName);
        f.Children.Add(picker.View);
        if (await Form("设置负责人 · " + n.Name, f, "保存", () => !picker.Selected ? "请选择负责人。" : null, minWidth: 440))
        {
            SetBusy(true, "正在更新组织负责人…");
            await Api.SetOrgManager(n, picker.Id, lifetime.Token);
            await Saved("组织负责人已更新。");
        }
    }

    private async Task Membership(OaPersonDto p)
    {
        var org = await Api.GetOrgOptionsAsync(lifetime.Token);
        if (!Current || org == null)
            return;
        var f = Stack(10);
        f.Children.Add(Text($"当前归属：{Show(p.Department)} / {Show(p.Team)}", 13, false, true));

        var options = new List<KeyValuePair<string, string>>();
        var lookup = new Dictionary<string, (string Dept, string Team)>();
        var visibleTeams = nodes.Where(n => n.Kind == "team").Select(n => n.Id).ToHashSet();
        foreach (var deptOption in org.Departments.Where(d => d.Enabled))
        {
            foreach (var teamOption in deptOption.TeamItems.Where(t => t.Enabled && visibleTeams.Contains(t.Id)))
            {
                var k = $"{deptOption.Id}:{teamOption.Id}";
                options.Add(KeyValuePair.Create(k, deptOption.Name + " / " + teamOption.Name));
                lookup[k] = (deptOption.Name, teamOption.Name);
            }
        }
        options.Add(KeyValuePair.Create("ungrouped", "未分组"));
        lookup["ungrouped"] = ("", "ungrouped");

        var target = new ThemedSelect(this, "选择目标部门与小组", searchable: true);
        target.SetOptions(options, "");
        f.Children.Add(Labeled("立即调入", target.View));

        if (!await Form("组织调动 · " + p.Name, f, "确认立即调动", () => !target.HasSelection ? "请选择目标部门和小组。" : null, minWidth: 440))
            return;
        var (dept, team) = lookup[target.SelectedKey];
        SetBusy(true, "正在办理组织调动…");
        await Api.Membership(p.Id, dept, team, lifetime.Token);
        await Saved("组织调动已办理，请核对当前归属和任职记录。");
    }

    private async Task Lifecycle(OaPersonDto p)
    {
        var kinds = new List<string>();
        if (p.Status == "active")
        {
            if (string.IsNullOrEmpty(p.Joined) && string.IsNullOrEmpty(p.Left))
                kinds.Add("hire");
            if (string.IsNullOrEmpty(p.Confirmed) && string.IsNullOrEmpty(p.Left))
                kinds.Add("confirm");
            kinds.Add("salary_change");
            if (string.IsNullOrEmpty(p.Left) && p.Id != identity?.User.Id)
                kinds.Add("leave_plan");
            if (!string.IsNullOrEmpty(p.Left))
                kinds.Add("rehire");
        }
        else if (p.Status == "disabled" && string.IsNullOrEmpty(p.Left) && p.Id != identity?.User.Id)
            kinds.Add("leave");
        if (kinds.Count == 0)
        {
            notice.Text = "当前状态无可办理的任职异动。";
            return;
        }

        var f = Stack(12);
        var kind = new SegmentedSelect(this, kinds.ToDictionary(x => x, x => ChangeNames[x]), kinds[0]);
        f.Children.Add(Labeled("异动类型", kind.View));
        var day = DayInput(f, "生效日期", Today);
        var note = Field(f, "调薪记录备注或审批单号", "", 300);
        note.Visibility = kind.SelectedKey == "salary_change" ? Visibility.Visible : Visibility.Collapsed;
        kind.SelectionChanged += k => note.Visibility = k == "salary_change" ? Visibility.Visible : Visibility.Collapsed;

        if (!await Form("任职异动 · " + p.Name, f, "确认登记", () => CheckDay(DayText(day)), minWidth: 440))
            return;
        SetBusy(true, "正在登记任职异动…");
        await Api.Change(p, kind.SelectedKey, DayText(day), kind.SelectedKey == "salary_change" ? note.Text : "", 0, [], [], lifetime.Token);
        await Saved(ChangeNames[kind.SelectedKey] + "已登记。");
    }

    private async Task TransferResponsibility(OaPersonDto person, string kind, int count)
    {
        var form = Stack(10);
        var label = kind == "approvals" ? "转交审批" : "更换直属主管";
        form.Children.Add(Text($"{person.Name} · 共 {count} 项待交接", 13, false, true));
        var recipient = new PersonPicker(this, "接手人", person.Id, false);
        form.Children.Add(recipient.View);
        if (!await Form(label, form, "确认交接", () => recipient.Id <= 0 ? "请选择接手人。" : null, minWidth: 440))
            return;
        SetBusy(true, "正在办理交接…");
        var changed = await Api.Transfer(person.Id, kind, recipient.Id, lifetime.Token);
        await Saved($"已向 {recipient.Caption} 交接 {changed} 项。");
    }

    private async Task DeactivatePerson(OaPersonDto person, PersonnelImpact impact)
    {
        if (!DirectoryAdmin || !impact.Finance.Ready || person.Id == identity?.User.Id || person.Management == "super_admin")
            return;
        var explanation = $"{person.Name} · 工号 {person.EmployeeNo?.ToString() ?? "未录入"}。停用后无法登录工作台。\n在办任务 {impact.Items.Count} 条，待核对店铺 {impact.Shops.Count} 家。离职日期请在「任职异动」中登记。";
        if (!await Confirm("停用账号", explanation, "确认停用", danger: true))
            return;
        SetBusy(true, "正在停用账号…");
        await Api.Deactivate(person.Id, lifetime.Token);
        await Saved("账号已停用。");
    }
}
