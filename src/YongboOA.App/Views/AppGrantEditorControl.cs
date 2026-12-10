using System.Net;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YongboOA.App.Controls;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 人事档案中的「工作台应用授权」编辑器。
/// 为选中的同事配置各业务应用档位，以及店铺、成本、计件金额和人员的可见范围。
/// 岗位预设只先填入页面，点「保存授权」后才写入。
/// </summary>
public sealed class AppGrantEditorControl : StackPanel
{
    private const double WideWidth = 560;

    private static readonly (string Value, string Label)[] ShopScopeOptions =
    [
        ("none", "无权限"),
        ("assigned", "仅负责的店铺"),
        ("all", "全公司全部店铺")
    ];

    private static readonly (string Value, string Label)[] PeopleScopeOptions =
    [
        ("self", "仅自己"),
        ("department", "本部门"),
        ("company", "全公司")
    ];

    private readonly WorkspaceStore _store;
    private readonly Action? _onOpenShopBindings;
    private readonly DispatcherQueue _queue;
    private CancellationTokenSource? _loadCts;
    private int _generation;
    private long _userId;
    private string _displayName = "";
    private string? _source;
    private bool _suppress;
    private bool _ready;
    private bool _saving;
    private bool _dirty;
    private string _baseline = "";
    private bool? _placedWide;

    private readonly List<AppLevelEditor> _appEditors = [];
    private readonly List<Slot> _appSlots = [];
    private Grid? _appsGrid;
    private Border? _statusHost;
    private TextBlock? _updatedText;
    private Border? _noticeBanner;
    private TextBlock? _noticeText;
    private ComboBox? _presetCombo;
    private TextBlock? _presetHint;
    private Button? _applyPresetButton;
    private ComboBox? _shopCombo;
    private TextBlock? _shopHint;
    private Button? _manageShopsButton;
    private ToggleSwitch? _costSwitch;
    private ToggleSwitch? _settlementSwitch;
    private ComboBox? _peopleCombo;
    private TextBlock? _peopleHint;
    private TextBox? _reasonBox;
    private TextBlock? _dirtyLabel;
    private Button? _saveButton;

    private ThemePalette Palette => _store.Settings.CurrentPalette;
    private bool CanEdit => _store.CanManageAppGrants;

    /// <param name="onOpenShopBindings">店铺范围为「仅负责的店铺」时，「管理负责店铺」要打开的页面。</param>
    public AppGrantEditorControl(WorkspaceStore store, Action? onOpenShopBindings = null)
    {
        _store = store;
        _onOpenShopBindings = onOpenShopBindings;
        _queue = DispatcherQueue.GetForCurrentThread() ?? DispatcherQueue
            ?? throw new InvalidOperationException("必须在界面线程创建工作台应用授权编辑器。");
        Spacing = 12;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        SizeChanged += OnSizeChanged;
        Unloaded += (_, _) =>
        {
            _generation++;
            CancelLoad();
        };
        RenderPrompt("请先选择一位同事，再配置工作台应用授权。");
    }

    /// <summary>载入指定同事的应用目录和当前授权。重复调用会取消并释放上一次尚未完成的读取。</summary>
    public void LoadForUser(long userId, string userDisplayName)
    {
        if (_queue.HasThreadAccess)
            LoadForUserCore(userId, userDisplayName);
        else
            _queue.TryEnqueue(() => LoadForUserCore(userId, userDisplayName));
    }

    private void LoadForUserCore(long userId, string userDisplayName)
    {
        _userId = userId;
        _displayName = string.IsNullOrWhiteSpace(userDisplayName) ? "未命名同事" : userDisplayName.Trim();
        var generation = ++_generation;
        if (userId <= 0)
        {
            CancelLoad();
            RenderPrompt("请先选择一位同事，再配置工作台应用授权。");
            return;
        }

        ReplaceLoadCts();
        var ct = _loadCts?.Token ?? CancellationToken.None;
        ShowLoading();
        _ = LoadAsync(generation, userId, ct);
    }

    private async Task LoadAsync(int generation, long userId, CancellationToken ct)
    {
        try
        {
            var catalogTask = _store.Api.AppGrants.GetCatalogAsync(ct);
            var grantsTask = _store.Api.AppGrants.GetUserGrantsAsync(userId, ct);
            await Task.WhenAll(catalogTask, grantsTask).ConfigureAwait(false);
            var catalog = await catalogTask.ConfigureAwait(false);
            var grants = await grantsTask.ConfigureAwait(false);
            if (generation != _generation) return;
            Dispatch(generation, () => RenderEditor(catalog, grants));
        }
        catch (Exception ex) when (IsCancellation(ex))
        {
            return;
        }
        catch (Exception ex)
        {
            if (generation != _generation) return;
            var api = FindApi(ex);
            Dispatch(generation, () =>
            {
                if (api?.StatusCode == HttpStatusCode.NotFound)
                    RenderUnavailable();
                else
                    RenderLoadError(api?.UserFriendlyMessage ?? "读取工作台授权失败，请稍后重试。");
            });
        }
    }

    private void ShowLoading()
    {
        ResetSurface();
        ApplyTheme();
        Children.Clear();
        Children.Add(BuildTitleCard(showStatus: false, showPresets: false, presets: []));

        var p = Palette;
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        row.Children.Add(new ProgressRing { IsActive = true, Width = 18, Height = 18 });
        row.Children.Add(new TextBlock
        {
            Text = "正在读取工作台授权…",
            FontSize = 13,
            Foreground = UiHelpers.Brush(p.Sub),
            VerticalAlignment = VerticalAlignment.Center
        });
        Children.Add(row);
    }

    private void RenderEditor(AppCatalogDto? catalog, UserAppGrantsDto? grants)
    {
        ResetSurface();
        _source = grants?.Source;
        _suppress = true;
        ApplyTheme();
        Children.Clear();

        var p = Palette;
        var canEdit = CanEdit;
        var apps = catalog?.Apps ?? [];
        var presets = catalog?.Presets ?? [];

        Children.Add(BuildTitleCard(showStatus: true, showPresets: canEdit, presets: presets, updatedAt: grants?.UpdatedAt));
        _noticeBanner = BuildNoticeBanner(p);
        Children.Add(_noticeBanner);
        if (grants == null)
        {
            ShowInlineNotice("还没有读到这名同事已保存的授权，下面先按空白起点显示。请核对每一项后再保存；若保存时提示尚未开通，等系统升级后再试。");
        }
        Children.Add(BuildBaselineHint(p));

        var visibleApps = 0;
        string? previousGroup = null;
        foreach (var app in apps)
        {
            if (app == null || string.IsNullOrWhiteSpace(app.AppCode)) continue;
            visibleApps++;
            var group = DisplayCopy(app.Group, "");
            if (group.Length > 0 && !string.Equals(group, previousGroup, StringComparison.Ordinal))
            {
                _appSlots.Add(new Slot(GroupHeading(group, p), FullWidth: true));
                previousGroup = group;
            }

            var level = LookupLevel(grants?.Apps, app.AppCode);
            _appSlots.Add(new Slot(BuildAppCard(app, level, canEdit, p), FullWidth: false));
        }

        if (visibleApps == 0)
        {
            Children.Add(HintText("暂时没有可配置的业务应用。", p));
        }
        else
        {
            Children.Add(SectionTitle("业务应用", p));
            _appsGrid = new Grid
            {
                ColumnSpacing = 10,
                RowSpacing = 10,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            Children.Add(_appsGrid);
            PlaceSlots(ActualWidth > WideWidth);
        }

        Children.Add(BuildVisibilityCard(grants?.DataVisibility, canEdit, p));
        if (canEdit)
            Children.Add(BuildSaveBar(p));

        _suppress = false;
        RefreshActiveStates();
        UpdateScopeHints();
        _ready = true;
        CaptureBaseline();
        UpdateSaveEnabled();
    }

    private UIElement BuildTitleCard(bool showStatus, bool showPresets, IReadOnlyList<AppGrantPresetDto> presets, string? updatedAt = null)
    {
        var p = Palette;
        var stack = new StackPanel { Spacing = 12 };
        var top = new Grid { ColumnSpacing = 12 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titles = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(_displayName) ? "工作台应用授权" : $"工作台应用授权 · {_displayName}",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });
        _updatedText = new TextBlock
        {
            FontSize = 12,
            Foreground = UiHelpers.Brush(p.Muted),
            TextWrapping = TextWrapping.Wrap
        };
        ApplyUpdatedCaption(_source, updatedAt);
        titles.Children.Add(_updatedText);
        top.Children.Add(titles);

        _statusHost = new Border
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        if (showStatus)
            SetStatus(_source);
        else
            _statusHost.Child = UiHelpers.StatusPill("正在读取", p);
        Grid.SetColumn(_statusHost, 1);
        top.Children.Add(_statusHost);
        stack.Children.Add(top);

        if (!CanEdit && showStatus)
        {
            stack.Children.Add(HintText("当前为查看状态，不能修改。", p));
        }

        if (showPresets)
        {
            var presetRow = BuildPresetRow(presets, p);
            if (presetRow != null)
            {
                stack.Children.Add(UiHelpers.HairlineHorizontal(p));
                stack.Children.Add(presetRow);
            }
        }

        return UiHelpers.Card(stack, p);
    }

    private FrameworkElement? BuildPresetRow(IReadOnlyList<AppGrantPresetDto> presets, ThemePalette p)
    {
        var combo = new ComboBox
        {
            PlaceholderText = "选择岗位预设",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 180
        };
        foreach (var preset in presets)
        {
            if (preset == null) continue;
            combo.Items.Add(new PresetItem(preset));
        }
        if (combo.Items.Count == 0) return null;

        _presetCombo = combo;
        _presetHint = new TextBlock
        {
            FontSize = 12,
            Foreground = UiHelpers.Brush(p.Muted),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        _applyPresetButton = UiHelpers.QuietButton("套用预设", p, 13, false, ApplySelectedPreset);
        _applyPresetButton.IsEnabled = false;

        combo.SelectionChanged += (_, _) =>
        {
            var selected = combo.SelectedItem as PresetItem;
            var description = DisplayCopy(selected?.Preset.Description, "");
            if (_presetHint != null)
            {
                _presetHint.Text = description;
                _presetHint.Visibility = description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            UpdateSaveEnabled();
        };

        var caption = new TextBlock
        {
            Text = "一键套用岗位预设",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            VerticalAlignment = VerticalAlignment.Center
        };
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(combo);
        Grid.SetColumn(_applyPresetButton, 1);
        row.Children.Add(_applyPresetButton);

        var block = new StackPanel { Spacing = 8 };
        block.Children.Add(caption);
        block.Children.Add(row);
        block.Children.Add(_presetHint);
        return block;
    }

    private FrameworkElement BuildAppCard(AppCatalogItemDto app, string currentLevel, bool canEdit, ThemePalette p)
    {
        var options = new List<(string Value, string Label)>();
        foreach (var level in app.Levels ?? [])
        {
            if (level == null || string.IsNullOrWhiteSpace(level.Value)) continue;
            options.Add((level.Value, LevelCaption(level)));
        }
        if (options.Count == 0)
            options.Add(("none", "不开放"));

        var combo = BuildCombo(options, currentLevel, canEdit, 148);
        combo.HorizontalAlignment = HorizontalAlignment.Right;
        combo.MaxWidth = 220;
        combo.Margin = new Thickness(0, 8, 12, 8);

        var bar = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(2),
            Margin = new Thickness(10, 10, 0, 10),
            VerticalAlignment = VerticalAlignment.Stretch
        };
        var badge = UiHelpers.TonePill("已开通", p.Good, 10);
        badge.VerticalAlignment = VerticalAlignment.Center;

        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8
        };
        titleRow.Children.Add(new TextBlock
        {
            Text = DisplayCopy(app.Name, "业务应用"),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        titleRow.Children.Add(badge);

        var left = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 10, 0, 10)
        };
        left.Children.Add(titleRow);
        var description = DisplayCopy(app.Description, "");
        if (description.Length > 0)
        {
            left.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 12,
                Foreground = UiHelpers.Brush(p.Muted),
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1
            });
        }

        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(bar);
        Grid.SetColumn(left, 1);
        grid.Children.Add(left);
        combo.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(combo, 2);
        grid.Children.Add(combo);

        var card = UiHelpers.Card(grid, p, new Thickness(0), 12);
        var editor = new AppLevelEditor(app.AppCode, combo, bar, badge, card);
        editor.Refresh(p);
        _appEditors.Add(editor);
        return card;
    }

    private UIElement BuildVisibilityCard(DataVisibilityDto? visibility, bool canEdit, ThemePalette p)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "数据可见性边界",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        stack.Children.Add(new TextBlock
        {
            Text = "决定这名同事能看到哪些店铺、成本和同事。",
            FontSize = 12,
            Foreground = UiHelpers.Brush(p.Muted),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 12)
        });

        _shopHint = LiveHint(p);
        _shopCombo = BuildCombo(ShopScopeOptions, visibility?.ShopScopeMode, canEdit, 180);
        if (_onOpenShopBindings != null)
        {
            _manageShopsButton = UiHelpers.QuietButton("管理负责店铺", p, 12, false, () => _onOpenShopBindings());
            _manageShopsButton.HorizontalAlignment = HorizontalAlignment.Stretch;
            _manageShopsButton.Visibility = Visibility.Collapsed;
        }
        stack.Children.Add(ChoiceRow("店铺数据范围", _shopCombo, _manageShopsButton, _shopHint, p));

        _costSwitch = BuildSwitch(visibility?.CanViewCost == true, canEdit);
        stack.Children.Add(SpacerLine(p));
        stack.Children.Add(SwitchRow(
            "查看商品成本与毛利",
            "开启后，可以在商品里看到成本和毛利。",
            _costSwitch,
            p));

        _settlementSwitch = BuildSwitch(visibility?.SettlementVisible == true, canEdit);
        stack.Children.Add(SpacerLine(p));
        stack.Children.Add(SwitchRow(
            "客户端可见计件金额",
            "开启后，这名同事在客户端能看到计件金额。",
            _settlementSwitch,
            p));

        _peopleHint = LiveHint(p);
        _peopleCombo = BuildCombo(PeopleScopeOptions, visibility?.PeopleScope, canEdit, 180);
        stack.Children.Add(SpacerLine(p));
        stack.Children.Add(ChoiceRow("组织人员可见范围", _peopleCombo, extra: null, _peopleHint, p));

        return UiHelpers.Card(stack, p);
    }

    private UIElement BuildSaveBar(ThemePalette p)
    {
        var stack = new StackPanel { Spacing = 10 };
        _reasonBox = new TextBox
        {
            PlaceholderText = "变更说明（选填）",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        stack.Children.Add(_reasonBox);

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _dirtyLabel = new TextBlock
        {
            Text = "有未保存的更改",
            FontSize = 12,
            Foreground = UiHelpers.Brush(p.Gold),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        row.Children.Add(_dirtyLabel);

        var reload = UiHelpers.QuietButton("重新加载", p, 13, false, () => LoadForUser(_userId, _displayName));
        Grid.SetColumn(reload, 1);
        row.Children.Add(reload);

        _saveButton = UiHelpers.PrimaryButton("保存授权", p, 13, () => _ = SaveAsync());
        Grid.SetColumn(_saveButton, 2);
        row.Children.Add(_saveButton);
        stack.Children.Add(row);
        return UiHelpers.Card(stack, p);
    }

    private void ApplySelectedPreset()
    {
        if (_saving || _presetCombo?.SelectedItem is not PresetItem item)
        {
            _store.ShowToast("请先选择一个岗位预设", "info");
            return;
        }

        _suppress = true;
        try
        {
            foreach (var editor in _appEditors)
                editor.Select(LookupLevel(item.Preset.Apps, editor.AppCode));
            WriteVisibility(item.Preset.DataVisibility);
        }
        finally
        {
            _suppress = false;
        }

        RefreshActiveStates();
        UpdateScopeHints();
        _dirty = Snapshot() != _baseline;
        UpdateDirtyHint();
        _store.ShowToast("已套用预设，可继续微调后点击保存", "info");
    }

    private async Task SaveAsync()
    {
        if (!CanEdit || _saving || !_ready || _userId <= 0) return;
        var generation = _generation;
        var userId = _userId;
        var name = _displayName;
        var request = CollectRequest();
        _saving = true;
        UpdateSaveEnabled();
        try
        {
            var saved = await _store.Api.AppGrants
                .SaveUserGrantsAsync(userId, request, CancellationToken.None)
                .ConfigureAwait(false);
            Dispatch(generation, () =>
            {
                ApplySaved(saved);
                _store.ShowToast($"已更新「{name}」的工作台应用授权", "checkmark");
            });
        }
        catch (YongboApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            Dispatch(generation, () => ShowInlineNotice(
                "当前服务还没有开通工作台应用授权，这次没有保存成功。已填写的内容还在，等系统升级后可以再点一次保存。"));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            var message = ex is YongboApiException api ? api.UserFriendlyMessage : "保存失败，请稍后重试。";
            Dispatch(generation, () => _store.ShowToast(message, "warn"));
        }
        finally
        {
            Dispatch(generation, () =>
            {
                _saving = false;
                UpdateSaveEnabled();
            });
        }
    }

    private void ApplySaved(UserAppGrantsDto? saved)
    {
        _suppress = true;
        try
        {
            if (saved != null)
            {
                foreach (var editor in _appEditors)
                    editor.Select(LookupLevel(saved.Apps, editor.AppCode));
                WriteVisibility(saved.DataVisibility);
            }
            if (_reasonBox != null) _reasonBox.Text = "";
        }
        finally
        {
            _suppress = false;
        }

        RefreshActiveStates();
        UpdateScopeHints();
        SetStatus(saved?.Source ?? "explicit");
        ApplyUpdatedCaption(_source, saved?.UpdatedAt);
        CaptureBaseline();
    }

    private SaveUserAppGrantsRequestDto CollectRequest()
    {
        var apps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var editor in _appEditors)
        {
            if (string.IsNullOrWhiteSpace(editor.AppCode)) continue;
            apps[editor.AppCode] = editor.SelectedValue;
        }

        return new SaveUserAppGrantsRequestDto
        {
            Apps = apps,
            DataVisibility = new DataVisibilityDto
            {
                ShopScopeMode = SelectedValue(_shopCombo, "none"),
                CanViewCost = _costSwitch?.IsOn == true,
                SettlementVisible = _settlementSwitch?.IsOn == true,
                PeopleScope = SelectedValue(_peopleCombo, "self")
            },
            Reason = _reasonBox?.Text.Trim() ?? ""
        };
    }

    private void WriteVisibility(DataVisibilityDto? visibility)
    {
        Select(_shopCombo, string.IsNullOrWhiteSpace(visibility?.ShopScopeMode) ? "none" : visibility!.ShopScopeMode);
        if (_costSwitch != null) _costSwitch.IsOn = visibility?.CanViewCost == true;
        if (_settlementSwitch != null) _settlementSwitch.IsOn = visibility?.SettlementVisible == true;
        Select(_peopleCombo, string.IsNullOrWhiteSpace(visibility?.PeopleScope) ? "self" : visibility!.PeopleScope);
    }

    private void OnEdited()
    {
        if (_suppress) return;
        RefreshActiveStates();
        UpdateScopeHints();
        if (!_ready) return;
        _dirty = Snapshot() != _baseline;
        UpdateDirtyHint();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_appsGrid == null || _appSlots.Count == 0) return;
        var wide = e.NewSize.Width > WideWidth;
        if (_placedWide == wide) return;
        PlaceSlots(wide);
    }

    private void PlaceSlots(bool wide)
    {
        if (_appsGrid == null) return;
        _placedWide = wide;
        _appsGrid.Children.Clear();
        _appsGrid.RowDefinitions.Clear();
        _appsGrid.ColumnDefinitions.Clear();
        _appsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (wide)
            _appsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var column = 0;
        var row = 0;
        foreach (var slot in _appSlots)
        {
            if (!wide || slot.FullWidth)
            {
                if (column != 0)
                {
                    column = 0;
                    row++;
                }
                EnsureRow(row);
                Grid.SetRow(slot.Element, row);
                Grid.SetColumn(slot.Element, 0);
                Grid.SetColumnSpan(slot.Element, wide ? 2 : 1);
                _appsGrid.Children.Add(slot.Element);
                row++;
                column = 0;
                continue;
            }

            EnsureRow(row);
            Grid.SetRow(slot.Element, row);
            Grid.SetColumn(slot.Element, column);
            Grid.SetColumnSpan(slot.Element, 1);
            _appsGrid.Children.Add(slot.Element);
            column++;
            if (column >= 2)
            {
                column = 0;
                row++;
            }
        }
    }

    private void EnsureRow(int row)
    {
        if (_appsGrid == null) return;
        while (_appsGrid.RowDefinitions.Count <= row)
            _appsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
    }

    private void RefreshActiveStates()
    {
        var p = Palette;
        foreach (var editor in _appEditors)
            editor.Refresh(p);
    }

    private void UpdateScopeHints()
    {
        if (_shopHint != null)
        {
            _shopHint.Text = SelectedValue(_shopCombo, "none") switch
            {
                "assigned" => "只能查看这名同事负责的店铺。",
                "all" => "可以查看全公司每一家店铺的经营数据。",
                "none" => "看不到任何店铺的经营数据。",
                _ => "按当前已保存的范围生效。"
            };
        }

        if (_manageShopsButton != null)
        {
            var assigned = string.Equals(SelectedValue(_shopCombo, "none"), "assigned", StringComparison.OrdinalIgnoreCase);
            _manageShopsButton.Visibility = assigned ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_peopleHint != null)
        {
            _peopleHint.Text = SelectedValue(_peopleCombo, "self") switch
            {
                "department" => "可以看到本部门的同事。",
                "company" => "可以看到全公司的同事。",
                "self" => "组织里只能看到自己。",
                _ => "按当前已保存的范围生效。"
            };
        }
    }

    private void UpdateDirtyHint()
    {
        if (_dirtyLabel == null) return;
        _dirtyLabel.Visibility = _dirty ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateSaveEnabled()
    {
        if (_saveButton != null)
        {
            _saveButton.IsEnabled = _ready && !_saving && CanEdit;
            if (_saveButton.Content is TextBlock label)
                label.Text = _saving ? "正在保存…" : "保存授权";
        }
        if (_applyPresetButton != null)
            _applyPresetButton.IsEnabled = !_saving && _presetCombo?.SelectedItem is PresetItem;
    }

    private void CaptureBaseline()
    {
        _baseline = Snapshot();
        _dirty = false;
        UpdateDirtyHint();
    }

    private string Snapshot()
    {
        var apps = string.Join('\n', _appEditors.Select(editor => $"{editor.AppCode}={editor.SelectedValue}"));
        return string.Join('\n',
            apps,
            SelectedValue(_shopCombo, "none"),
            _costSwitch?.IsOn == true ? "1" : "0",
            _settlementSwitch?.IsOn == true ? "1" : "0",
            SelectedValue(_peopleCombo, "self"));
    }

    private void SetStatus(string? source)
    {
        _source = source;
        if (_statusHost == null) return;
        var explicitGrant = string.Equals(source, "explicit", StringComparison.OrdinalIgnoreCase);
        var text = explicitGrant ? "已按应用授权配置" : "继承自现有权限（保存后生效）";
        _statusHost.Child = UiHelpers.StatusPill(text, Palette);
    }

    private void ApplyUpdatedCaption(string? source, string? updatedAt)
    {
        if (_updatedText == null) return;
        var caption = FormatUpdated(source, updatedAt);
        _updatedText.Text = caption;
        _updatedText.Visibility = caption.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowInlineNotice(string message)
    {
        if (_noticeText == null || _noticeBanner == null)
        {
            _store.ShowToast(message, "info");
            return;
        }
        _noticeText.Text = message;
        _noticeBanner.Visibility = Visibility.Visible;
    }

    private void RenderUnavailable()
    {
        ResetSurface();
        ApplyTheme();
        Children.Clear();
        Children.Add(MessageCard(
            string.IsNullOrEmpty(_displayName) ? "工作台应用授权" : $"工作台应用授权 · {_displayName}",
            "当前服务还没有这项配置。等系统升级完成后，就可以为同事安排各业务应用，以及店铺、成本和人员的可见范围。",
            "info",
            retry: _userId > 0));
    }

    private void RenderLoadError(string message)
    {
        ResetSurface();
        ApplyTheme();
        Children.Clear();
        Children.Add(MessageCard(
            string.IsNullOrEmpty(_displayName) ? "工作台应用授权" : $"工作台应用授权 · {_displayName}",
            message,
            "warn",
            retry: _userId > 0));
    }

    private void RenderPrompt(string message)
    {
        ResetSurface();
        ApplyTheme();
        Children.Clear();
        Children.Add(MessageCard("工作台应用授权", message, "info", retry: false));
    }

    private void ResetSurface()
    {
        _ready = false;
        _dirty = false;
        _saving = false;
        _baseline = "";
        _placedWide = null;
        _appEditors.Clear();
        _appSlots.Clear();
        _appsGrid = null;
        _statusHost = null;
        _updatedText = null;
        _noticeBanner = null;
        _noticeText = null;
        _presetCombo = null;
        _presetHint = null;
        _applyPresetButton = null;
        _shopCombo = null;
        _shopHint = null;
        _manageShopsButton = null;
        _costSwitch = null;
        _settlementSwitch = null;
        _peopleCombo = null;
        _peopleHint = null;
        _reasonBox = null;
        _dirtyLabel = null;
        _saveButton = null;
    }

    private void ApplyTheme()
    {
        var p = Palette;
        RequestedTheme = p.IsDark ? ElementTheme.Dark : ElementTheme.Light;
        UiHelpers.ApplyAccentResources(Resources, p);
    }

    private void ReplaceLoadCts()
    {
        var previous = _loadCts;
        _loadCts = new CancellationTokenSource();
        DisposeCts(previous);
    }

    private void CancelLoad()
    {
        var previous = _loadCts;
        _loadCts = null;
        DisposeCts(previous);
    }

    private void Dispatch(int generation, Action action)
    {
        void Run()
        {
            if (generation != _generation) return;
            try
            {
                action();
            }
            catch (Exception)
            {
                _store.ShowToast("界面刷新失败，请重新加载。", "warn");
            }
        }

        if (_queue.HasThreadAccess) Run();
        else _queue.TryEnqueue(Run);
    }

    private ComboBox BuildCombo(IReadOnlyList<(string Value, string Label)> options, string? current, bool enabled, double minWidth)
    {
        var combo = new ComboBox
        {
            MinWidth = minWidth,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = enabled
        };
        var wanted = string.IsNullOrWhiteSpace(current) ? "" : current.Trim();
        var matched = false;
        foreach (var option in options)
        {
            if (string.IsNullOrWhiteSpace(option.Value)) continue;
            combo.Items.Add(new LabeledValue(option.Value, option.Label));
            if (string.Equals(option.Value, wanted, StringComparison.OrdinalIgnoreCase))
                matched = true;
        }
        if (!matched && wanted.Length > 0)
            combo.Items.Add(new LabeledValue(wanted, "当前已保存的配置"));

        var initial = wanted.Length > 0
            ? wanted
            : options.Count > 0 ? options[0].Value : AppGrantLevels.None;
        Select(combo, initial);
        combo.SelectionChanged += (_, _) => OnEdited();
        return combo;
    }

    private ToggleSwitch BuildSwitch(bool isOn, bool enabled)
    {
        var toggle = new ToggleSwitch
        {
            IsOn = isOn,
            IsEnabled = enabled,
            OnContent = "开",
            OffContent = "关",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        toggle.Toggled += (_, _) => OnEdited();
        return toggle;
    }

    private UIElement MessageCard(string title, string detail, string icon, bool retry)
    {
        var p = Palette;
        var tint = icon == "warn" ? p.Bad : p.Gold;
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(UiHelpers.Icon(icon, 16, UiHelpers.Brush(tint)));

        var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });
        text.Children.Add(new TextBlock
        {
            Text = detail,
            FontSize = 12.5,
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        if (retry)
        {
            var button = UiHelpers.QuietButton("重新加载", p, 12, false, () => LoadForUser(_userId, _displayName));
            button.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(button, 2);
            row.Children.Add(button);
        }
        return UiHelpers.Card(row, p);
    }

    private Border BuildNoticeBanner(ThemePalette p)
    {
        _noticeText = new TextBlock
        {
            FontSize = 12.5,
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(UiHelpers.Icon("info", 15, UiHelpers.Brush(p.Gold)));
        Grid.SetColumn(_noticeText, 1);
        row.Children.Add(_noticeText);
        return new Border
        {
            Background = UiHelpers.Brush(p.GoldBg),
            BorderBrush = UiHelpers.Brush(p.GoldLine),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8, 12, 8),
            Visibility = Visibility.Collapsed,
            Child = row
        };
    }

    private static UIElement BuildBaselineHint(ThemePalette p)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(UiHelpers.Icon("info", 14, UiHelpers.Brush(p.Sub)));
        var text = new TextBlock
        {
            Text = "工作台首页、企业消息、个人中心与通知为全员默认基础功能，无需单独配置。",
            FontSize = 12,
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return new Border
        {
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8, 12, 8),
            Child = row
        };
    }

    private static FrameworkElement ChoiceRow(string title, ComboBox combo, Button? extra, TextBlock hint, ThemePalette p)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });
        text.Children.Add(hint);
        grid.Children.Add(text);

        var right = new StackPanel
        {
            Spacing = 6,
            MinWidth = 180,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        right.Children.Add(combo);
        if (extra != null) right.Children.Add(extra);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    private static FrameworkElement SwitchRow(string title, string subtitle, ToggleSwitch toggle, ThemePalette p)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });
        text.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 12,
            Foreground = UiHelpers.Brush(p.Muted),
            TextWrapping = TextWrapping.Wrap
        });
        grid.Children.Add(text);
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);
        return grid;
    }

    private static TextBlock SectionTitle(string text, ThemePalette p) => new()
    {
        Text = text,
        FontSize = 13,
        FontWeight = FontWeights.SemiBold,
        Foreground = UiHelpers.Brush(p.Fg),
        Margin = new Thickness(2, 2, 0, 0)
    };

    private static TextBlock GroupHeading(string text, ThemePalette p) => new()
    {
        Text = text,
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        Foreground = UiHelpers.Brush(p.Sub),
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(4, 4, 0, 0)
    };

    private static TextBlock HintText(string text, ThemePalette p) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = UiHelpers.Brush(p.Muted),
        TextWrapping = TextWrapping.Wrap
    };

    private static TextBlock LiveHint(ThemePalette p) => new()
    {
        FontSize = 12,
        Foreground = UiHelpers.Brush(p.Muted),
        TextWrapping = TextWrapping.Wrap
    };

    private static FrameworkElement SpacerLine(ThemePalette p)
    {
        var line = UiHelpers.HairlineHorizontal(p);
        line.Margin = new Thickness(0, 10, 0, 10);
        return line;
    }

    private static void Select(ComboBox? combo, string value)
    {
        if (combo == null) return;
        LabeledValue? fallback = null;
        foreach (var item in combo.Items)
        {
            if (item is not LabeledValue choice) continue;
            fallback ??= choice;
            if (!string.Equals(choice.Value, value, StringComparison.OrdinalIgnoreCase)) continue;
            combo.SelectedItem = choice;
            return;
        }
        combo.SelectedItem = fallback;
    }

    private static string SelectedValue(ComboBox? combo, string fallback)
    {
        if (combo?.SelectedItem is LabeledValue item && !string.IsNullOrWhiteSpace(item.Value))
            return item.Value;
        return fallback;
    }

    private static string LookupLevel(IEnumerable<KeyValuePair<string, string>>? apps, string appCode)
    {
        if (apps == null || string.IsNullOrWhiteSpace(appCode)) return "none";
        foreach (var pair in apps)
        {
            if (!string.Equals(pair.Key, appCode, StringComparison.OrdinalIgnoreCase)) continue;
            return string.IsNullOrWhiteSpace(pair.Value) ? "none" : pair.Value;
        }
        return "none";
    }

    private static string LevelCaption(AppLevelOptionDto level)
    {
        var label = DisplayCopy(level.Label, "");
        if (label.Length > 0) return label;
        var description = DisplayCopy(level.Description, "");
        if (description.Length > 0) return description;
        return IsNone(level.Value) ? "不可用" : "已配置";
    }

    private static string FormatUpdated(string? source, string? updatedAt)
    {
        if (!string.Equals(source, "explicit", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(updatedAt))
            return "";
        if (DateTimeOffset.TryParse(updatedAt, out var dto))
            return $"最近保存 {dto.ToLocalTime():yyyy-MM-dd HH:mm}";
        return $"最近保存 {updatedAt.Trim()}";
    }

    /// <summary>界面只展示中文名称。蛇形权限码一律不出现在下拉框和标题里。</summary>
    private static string DisplayCopy(string? text, string fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        var trimmed = text.Trim();
        if (!trimmed.Contains('_'))
            return IsRawCode(trimmed) ? fallback : trimmed;

        var kept = new List<string>();
        foreach (var part in trimmed.Split([' ', '，', '、', '/', '|'], StringSplitOptions.RemoveEmptyEntries))
        {
            var piece = part.Trim().Trim('（', '）', '(', ')', '【', '】', '[', ']');
            if (piece.Contains('_') || IsRawCode(piece)) continue;
            if (piece.Any(static c => c is >= '\u4E00' and <= '\u9FFF'))
                kept.Add(piece);
        }
        return kept.Count == 0 ? fallback : string.Join(" ", kept);
    }

    private static bool IsRawCode(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        foreach (var c in text)
        {
            if (c is >= '\u4E00' and <= '\u9FFF') return false;
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-')) return false;
        }
        return true;
    }

    private static bool IsNone(string? value) => !AppGrantCodes.IsGranted(value);

    private static bool IsCancellation(Exception ex)
    {
        if (ex is OperationCanceledException or ObjectDisposedException) return true;
        if (ex is AggregateException aggregate)
            return aggregate.Flatten().InnerExceptions.All(IsCancellation);
        return ex.InnerException != null && IsCancellation(ex.InnerException);
    }

    private static YongboApiException? FindApi(Exception ex) => ex switch
    {
        YongboApiException api => api,
        AggregateException aggregate => aggregate.Flatten().InnerExceptions.Select(FindApi).FirstOrDefault(static found => found != null),
        _ => ex.InnerException != null ? FindApi(ex.InnerException) : null
    };

    private static void DisposeCts(CancellationTokenSource? cts)
    {
        if (cts == null) return;
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
        try { cts.Dispose(); }
        catch (ObjectDisposedException) { }
    }

    private readonly record struct Slot(FrameworkElement Element, bool FullWidth);

    private sealed class LabeledValue(string value, string label)
    {
        public string Value { get; } = value;
        public string Label { get; } = label;
        public override string ToString() => string.IsNullOrWhiteSpace(Label) ? "已配置" : Label;
    }

    private sealed class PresetItem(AppGrantPresetDto preset)
    {
        public AppGrantPresetDto Preset { get; } = preset;
        public override string ToString()
        {
            var name = DisplayCopy(Preset.Name, "");
            return name.Length > 0 ? name : "未命名预设";
        }
    }

    private sealed class AppLevelEditor(string appCode, ComboBox combo, Border activeBar, Border activeBadge, Border card)
    {
        public string AppCode { get; } = appCode;
        public string SelectedValue
            => combo.SelectedItem is LabeledValue item && !string.IsNullOrWhiteSpace(item.Value) ? item.Value : AppGrantLevels.None;

        public void Select(string value) => AppGrantEditorControl.Select(combo, value);

        public void Refresh(ThemePalette palette)
        {
            var active = !IsNone(SelectedValue);
            activeBar.Background = active ? UiHelpers.Brush(palette.Good) : UiHelpers.Brush(0, 0, 0, 0);
            card.BorderBrush = active
                ? UiHelpers.Brush(120, palette.Good.R, palette.Good.G, palette.Good.B)
                : UiHelpers.Brush(palette.Line);
            card.Background = active
                ? UiHelpers.Brush(28, palette.Good.R, palette.Good.G, palette.Good.B)
                : UiHelpers.Brush(palette.Card);
            activeBadge.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
