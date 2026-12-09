using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.Core.Api;

namespace YongboOA.App.Views;
public sealed partial class PersonnelView
{
    /// <summary>在「档案」概览页内联呈现本人当前负责店铺，直连人-店经营关系。</summary>
    private async Task LoadProfileShopsPreview(OaPersonDto person, StackPanel host)
    {
        try
        {
            var result = await Api.TermShops(person.Id, Today, "", lifetime.Token);
            if (!Current || selected != person || detailSection != "档案" || host.Parent == null)
                return;
            CacheShopLabels(result.Bound);
            CacheShopLabels(result.Items);
            var current = result.Bound.Where(x => x.Bound).ToList();
            host.Children.Clear();
            if (current.Count == 0) return;

            var pal = P;
            var hdr = new Grid { ColumnSpacing = 8 };
            hdr.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            hdr.Children.Add(Eyebrow($"当前负责店铺（{current.Count} 家）"));
            var gotoShops = UiHelpers.GhostButton("调店 / 交接 →", pal, S(11.5), () =>
            {
                detailSection = "店铺";
                RenderDetail();
            });
            gotoShops.Padding = new Thickness(6, 1, 6, 1);
            gotoShops.MinHeight = 22;
            Grid.SetColumn(gotoShops, 1);
            hdr.Children.Add(gotoShops);
            host.Children.Add(hdr);

            var listStack = Stack(0);
            var shown = current.Take(4).ToList();
            for (int i = 0; i < shown.Count; i++)
            {
                var shop = shown[i];
                var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(14, 9, 14, 9) };
                row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                var nameTb = Text(shop.Name, 13, true);
                nameTb.TextTrimming = TextTrimming.CharacterEllipsis;
                nameTb.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(nameTb);

                var right = Row(6);
                right.VerticalAlignment = VerticalAlignment.Center;
                if (!string.IsNullOrWhiteSpace(shop.Platform))
                {
                    right.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(6, 1.5, 6, 1.5),
                        Background = pal.IsDark ? UiHelpers.Brush(16, 255, 255, 255) : UiHelpers.Brush(12, 0, 0, 0),
                        BorderBrush = UiHelpers.Brush(pal.Line),
                        BorderThickness = new Thickness(1),
                        Child = Text(shop.Platform, 11, false, true)
                    });
                }
                right.Children.Add(new TextBlock
                {
                    Text = shop.Id,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(11.5),
                    Foreground = UiHelpers.Brush(pal.Muted),
                    VerticalAlignment = VerticalAlignment.Center
                });
                Grid.SetColumn(right, 1);
                row.Children.Add(right);

                listStack.Children.Add(new Border
                {
                    BorderBrush = UiHelpers.Brush(pal.Line),
                    BorderThickness = new Thickness(0, 0, 0, i < shown.Count - 1 || current.Count > shown.Count ? 1 : 0),
                    Child = row
                });
            }
            if (current.Count > shown.Count)
            {
                var more = UiHelpers.GhostButton($"查看全部 {current.Count} 家店铺", pal, S(12), () =>
                {
                    detailSection = "店铺";
                    RenderDetail();
                });
                more.HorizontalAlignment = HorizontalAlignment.Left;
                more.Margin = new Thickness(8, 4, 8, 4);
                listStack.Children.Add(more);
            }
            host.Children.Add(UiHelpers.Card(listStack, pal, new Thickness(0), 10));
        }
        catch
        {
            // 概览页店铺预览读取失败时静默略过，不影响基础档案查阅
        }
    }

    private async Task LoadCurrentShops(OaPersonDto person)
    {
        var pane = Stack(8);
        detail.Children.Add(pane);
        var loadingRow = Row(8);
        loadingRow.Children.Add(new ProgressRing { Width = 14, Height = 14, IsActive = true });
        loadingRow.Children.Add(Text("读取当前负责店铺…", 12.5, false, true));
        pane.Children.Add(loadingRow);
        try
        {
            var result = await Api.TermShops(person.Id, Today, "", lifetime.Token);
            if (!Current || selected != person || detailSection != "店铺" || pane.Parent == null)
                return;
            CacheShopLabels(result.Bound);
            CacheShopLabels(result.Items);
            pane.Children.Clear();
            var pal = P;
            var current = result.Bound.Where(x => x.Bound).ToList();
            pane.Children.Add(Eyebrow($"当前负责店铺（{current.Count} 家）"));
            if (current.Count == 0)
            {
                var empty = Stack(4);
                empty.Padding = new Thickness(16, 16, 16, 16);
                empty.Children.Add(Text("当前未负责任何店铺", 13, true));
                empty.Children.Add(Text("点击右上角「调店 / 交接」可配置本人负责的店铺。", 12, false, true));
                pane.Children.Add(UiHelpers.Card(empty, pal, new Thickness(0), 10));
                return;
            }

            var listStack = Stack(0);
            for (int i = 0; i < current.Count; i++)
            {
                var shop = current[i];
                var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 11, 14, 11) };
                row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

                var nameTb = Text(shop.Name, 13.5, true);
                nameTb.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(nameTb);

                var meta = Row(8);
                meta.VerticalAlignment = VerticalAlignment.Center;
                if (!string.IsNullOrWhiteSpace(shop.Platform))
                {
                    meta.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(7, 2, 7, 2),
                        Background = pal.IsDark ? UiHelpers.Brush(16, 255, 255, 255) : UiHelpers.Brush(12, 0, 0, 0),
                        BorderBrush = UiHelpers.Brush(pal.Line),
                        BorderThickness = new Thickness(1),
                        Child = Text(shop.Platform, 11.5, false, true)
                    });
                }
                meta.Children.Add(new TextBlock
                {
                    Text = shop.Id,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(pal.Muted),
                    VerticalAlignment = VerticalAlignment.Center
                });
                Grid.SetColumn(meta, 1);
                row.Children.Add(meta);

                listStack.Children.Add(new Border
                {
                    BorderBrush = UiHelpers.Brush(pal.Line),
                    BorderThickness = new Thickness(0, 0, 0, i < current.Count - 1 ? 1 : 0),
                    Child = row
                });
            }
            pane.Children.Add(UiHelpers.Card(listStack, pal, new Thickness(0), 10));
        }
        catch (Exception e)
        {
            if (Current && pane.Parent != null)
            {
                pane.Children.Clear();
                pane.Children.Add(Text(Message(e), 12.5));
            }
        }
    }

    private async Task LoadImpactPanel(OaPersonDto person)
    {
        var pane = Stack(14);
        detail.Children.Add(pane);
        var loadingRow = Row(8);
        loadingRow.Children.Add(new ProgressRing { Width = 14, Height = 14, IsActive = true });
        loadingRow.Children.Add(Text("读取交接事项…", 12.5, false, true));
        pane.Children.Add(loadingRow);
        try
        {
            var impact = await Api.Handover(person.Id, lifetime.Token);
            if (!Current || selected != person || detailSection != "交接" || pane.Parent == null)
                return;

            if (impact.Shops.Any(id => !shopLabels.ContainsKey(id)))
            {
                try
                {
                    var termShops = await Api.TermShops(person.Id, Today, "", lifetime.Token);
                    CacheShopLabels(termShops.Bound);
                    CacheShopLabels(termShops.Items);
                }
                catch
                {
                }
                if (!Current || selected != person || detailSection != "交接" || pane.Parent == null)
                    return;
            }

            pane.Children.Clear();
            var pal = P;
            var f = impact.Finance;

            var overviewSection = Stack(8);
            overviewSection.Children.Add(Eyebrow("交接核查概览"));
            var kpiGrid = new Grid();
            for (int c = 0; c < 3; c++)
                kpiGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            kpiGrid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            kpiGrid.RowDefinitions.Add(new() { Height = GridLength.Auto });

            var metrics = new (string Label, int Count, string Unit)[]
            {
                ("待审单据", f.Pending, "笔"),
                ("后续审批", f.Future, "笔"),
                ("固定模板", f.TemplateCount, "个"),
                ("直属下属", f.Subordinates.Count + f.Outside, "人"),
                ("在办任务", impact.Items.Count, "条"),
                ("待核对店铺", impact.Shops.Count, "家")
            };
            for (int i = 0; i < metrics.Length; i++)
            {
                var (lbl, cnt, unit) = metrics[i];
                int r = i / 3, c = i % 3;
                var cell = Stack(3);
                cell.Children.Add(Text(lbl, 11.5, false, true));
                var numRow = Row(4);
                numRow.Children.Add(new TextBlock
                {
                    Text = cnt.ToString(),
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(18),
                    FontWeight = FontWeights.Bold,
                    Foreground = UiHelpers.Brush(cnt > 0 ? pal.Fg : pal.Muted)
                });
                var unitTb = Text(unit, 11.5, false, true);
                unitTb.VerticalAlignment = VerticalAlignment.Bottom;
                unitTb.Margin = new Thickness(0, 0, 0, 2);
                numRow.Children.Add(unitTb);
                cell.Children.Add(numRow);

                var wrap = new Border
                {
                    Padding = new Thickness(14, 11, 14, 11),
                    BorderBrush = UiHelpers.Brush(pal.Line),
                    BorderThickness = new Thickness(c > 0 ? 1 : 0, 0, 0, r == 0 ? 1 : 0),
                    Child = cell
                };
                Grid.SetRow(wrap, r);
                Grid.SetColumn(wrap, c);
                kpiGrid.Children.Add(wrap);
            }
            overviewSection.Children.Add(UiHelpers.Card(kpiGrid, pal, new Thickness(0), 10));
            pane.Children.Add(overviewSection);

            var actionRow = Row(8);
            if (f.CanTransfer && f.Approvals.Count > 0)
                actionRow.Children.Add(ActionButton($"转交审批（{f.Approvals.Count}）", () => Run(() => TransferResponsibility(person, "approvals", f.Approvals.Count)), primary: true));
            if (f.Subordinates.Count > 0 && f.Outside == 0)
                actionRow.Children.Add(ActionButton($"更换直属主管（{f.Subordinates.Count}）", () => Run(() => TransferResponsibility(person, "subordinates", f.Subordinates.Count))));
            if (actionRow.Children.Count > 0)
                pane.Children.Add(actionRow);

            var refItems = new List<(string Category, string Detail)>();
            foreach (var t in impact.Items)
                refItems.Add(("设计任务", $"{t.Number} · {t.Title} · {t.Status}"));
            foreach (var a in f.Approvals.Where(a => !string.IsNullOrEmpty(a.Id)))
                refItems.Add(("待办审批", $"{a.Template} ({a.Id})"));
            foreach (var t in f.Templates.Where(t => !string.IsNullOrEmpty(t.Id)))
                refItems.Add(("固定模板", $"{t.Name} ({t.Id})"));
            foreach (var report in f.Subordinates)
                refItems.Add(("直属下属", report.Name));
            foreach (var shop in impact.Shops)
                refItems.Add(("负责店铺", ResolveShopLabel(shop)));

            if (refItems.Count > 0)
            {
                var refSection = Stack(8);
                refSection.Children.Add(Eyebrow($"涉及事项明细（{refItems.Count}）"));
                var refList = Stack(0);
                for (int i = 0; i < refItems.Count; i++)
                {
                    var (cat, desc) = refItems[i];
                    var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 9, 14, 9) };
                    row.ColumnDefinitions.Add(new() { Width = new(78) });
                    row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                    var tag = Text(cat, 12, false, true);
                    tag.VerticalAlignment = VerticalAlignment.Center;
                    row.Children.Add(tag);
                    var val = Text(desc, 12.5);
                    val.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(val, 1);
                    row.Children.Add(val);
                    refList.Children.Add(new Border
                    {
                        BorderBrush = UiHelpers.Brush(pal.Line),
                        BorderThickness = new Thickness(0, 0, 0, i < refItems.Count - 1 ? 1 : 0),
                        Child = row
                    });
                }
                refSection.Children.Add(UiHelpers.Card(refList, pal, new Thickness(0), 10));
                pane.Children.Add(refSection);
            }

            var notes = new List<string>();
            if (f.Outside > 0)
                notes.Add($"{f.Outside} 名下属在权限范围外，需由相应负责人办理。");
            if (!f.PaymentCovered && f.Payments > 0)
                notes.Add($"共享待付款池仍有 {f.Payments} 笔，需先指定其他有权付款的经办人。");
            if (!f.Ready)
                notes.Add("请先处理尚未完成的审批、模板、付款经办或直属下属交接后，方可停用账号。");

            if (notes.Count > 0)
            {
                var warnStack = Stack(4);
                foreach (var n in notes)
                    warnStack.Children.Add(Text(n, 12.5, false, true));
                pane.Children.Add(UiHelpers.Card(warnStack, pal, new Thickness(14, 11, 14, 11), 10));
            }
            else if (DirectoryAdmin && person.Status == "active" && person.Id != identity?.User.Id && person.Management != "super_admin")
            {
                var dangerGrid = new Grid { ColumnSpacing = 12 };
                dangerGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                dangerGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                var descStack = Stack(2);
                descStack.Children.Add(Text("交接前提已满足，可停用此账号", 13, true));
                descStack.Children.Add(Text("停用后该账号将无法登录，离职日期可在「任职异动」中登记。", 12, false, true));
                dangerGrid.Children.Add(descStack);
                var stopBtn = ActionButton("停用账号", () => Run(() => DeactivatePerson(person, impact)), danger: true);
                stopBtn.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(stopBtn, 1);
                dangerGrid.Children.Add(stopBtn);
                pane.Children.Add(UiHelpers.Card(dangerGrid, pal, new Thickness(14, 12, 14, 12), 10));
            }
        }
        catch (Exception e)
        {
            if (Current && pane.Parent != null)
            {
                pane.Children.Clear();
                pane.Children.Add(Text(Message(e), 12.5));
                pane.Children.Add(ActionButton("重新读取", RenderDetail));
            }
        }
    }

    private async Task TermChange(OaPersonDto p)
    {
        var f = Stack(12);
        var mode = new SegmentedSelect(this, new Dictionary<string, string>
        {
            ["handover"] = "将店铺交给接手人",
            ["shop_transfer"] = "调整本人负责的店铺"
        }, "handover");
        f.Children.Add(Labeled("操作方式", mode.View));
        var day = DayInput(f, "生效日期", Today, futureOnly: true);
        var picker = new PersonPicker(this, "接手人", p.Id, false);
        f.Children.Add(picker.View);
        var outgoing = Stack(3);
        f.Children.Add(Text("当前店铺 · 选择需移交的店铺", 13, true));
        f.Children.Add(outgoing);
        var incoming = Stack(6);
        f.Children.Add(incoming);
        incoming.Visibility = Visibility.Collapsed;
        var keyword = MakeInput("搜索接管的新店铺", "", 128, "输入店铺名称或 ID");
        var matches = Stack(3);
        var selectedNew = Text("", 12, false, true);
        selectedNew.Visibility = Visibility.Collapsed;
        var info = Text("", 12.5, false, true);
        info.Visibility = Visibility.Collapsed;
        void SetInfo(string msg, bool isError = false)
        {
            info.Text = msg;
            info.Foreground = UiHelpers.Brush(isError ? P.Bad : P.Muted);
            info.Visibility = string.IsNullOrWhiteSpace(msg) ? Visibility.Collapsed : Visibility.Visible;
        }
        void UpdateSelectedNew(string text)
        {
            selectedNew.Text = string.IsNullOrWhiteSpace(text) ? "" : "已选接管：" + text;
            selectedNew.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
        }
        f.Children.Add(info);
        var from = new HashSet<string>();
        var to = new Dictionary<string, string>();
        var names = new Dictionary<string, string>();
        int generation = 0;
        string? loadedDate = null;
        bool closed = false;
        async Task Search()
        {
            var number = ++generation;
            var date = DayText(day);
            var kind = mode.SelectedKey;
            if (CheckDay(date) != null)
            {
                SetInfo("请输入有效日期", isError: true);
                return;
            }

            SetInfo("正在查询可变更店铺…");
            try
            {
                var response = await Api.TermShops(p.Id, date, keyword.Text, lifetime.Token);
                if (closed || !Current || number != generation)
                    return;
                CacheShopLabels(response.Bound);
                CacheShopLabels(response.Items);
                loadedDate = date;
                SetInfo("");
                outgoing.Children.Clear();
                matches.Children.Clear();
                var options = response.Bound.Where(x => kind == "handover" || x.Bound).ToList();
                from.IntersectWith(options.Select(x => x.Id));
                foreach (var item in options)
                {
                    names[item.Id] = item.Label;
                    var check = new CheckBox
                    {
                        Content = item.Label,
                        FontSize = S(13),
                        IsChecked = from.Contains(item.Id)
                    };
                    check.Checked += (_, _) => from.Add(item.Id);
                    check.Unchecked += (_, _) => from.Remove(item.Id);
                    outgoing.Children.Add(check);
                }

                if (options.Count == 0)
                    outgoing.Children.Add(Text("该日期没有可移交的店铺。", 12.5, false, true));
                foreach (var item in response.Items)
                {
                    var check = new CheckBox
                    {
                        Content = item.Label,
                        FontSize = S(13),
                        IsChecked = to.ContainsKey(item.Id)
                    };
                    check.Checked += (_, _) =>
                    {
                        to[item.Id] = item.Label;
                        UpdateSelectedNew(string.Join("、", to.Values));
                    };
                    check.Unchecked += (_, _) =>
                    {
                        to.Remove(item.Id);
                        UpdateSelectedNew(string.Join("、", to.Values));
                    };
                    matches.Children.Add(check);
                }
            }
            catch (Exception ex)
            {
                if (!closed && Current && generation == number)
                {
                    loadedDate = null;
                    SetInfo(Message(ex), isError: true);
                }
            }
        }

        var searchBar = new Grid { ColumnSpacing = 6 };
        searchBar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        searchBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        searchBar.Children.Add(keyword);
        var find = ActionButton("查询", async () => await Search());
        find.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(find, 1);
        searchBar.Children.Add(find);
        incoming.Children.Add(searchBar);
        incoming.Children.Add(matches);
        incoming.Children.Add(selectedNew);

        mode.SelectionChanged += async k =>
        {
            bool hand = k == "handover";
            picker.View.Visibility = hand ? Visibility.Visible : Visibility.Collapsed;
            incoming.Visibility = hand ? Visibility.Collapsed : Visibility.Visible;
            from.Clear();
            to.Clear();
            UpdateSelectedNew("");
            loadedDate = null;
            await Search();
        };
        day.DateChanged += async (_, _) =>
        {
            generation++;
            loadedDate = null;
            from.Clear();
            to.Clear();
            outgoing.Children.Clear();
            matches.Children.Clear();
            UpdateSelectedNew("");
            await Search();
        };
        await Search();
        if (!Current)
            return;
        try
        {
            if (!await Form("店铺任期 · " + p.Name, f, "核对变更", () =>
                loadedDate != DayText(day) ? "请等待该日期的店铺清单返回，或重试查询。"
                : string.CompareOrdinal(DayText(day), Today) < 0 ? "生效日须为今天或以后。"
                : mode.SelectedKey == "handover" && (picker.Id <= 0 || from.Count == 0) ? "请选择移交店铺和接手人。"
                : from.Count + to.Count == 0 ? "请选择有变动的店铺。"
                : null,
                minWidth: 480))
                return;
        }
        finally
        {
            closed = true;
        }

        bool handover = mode.SelectedKey == "handover";
        string summary = $"{p.Name} · {DayText(day)}\n移出：{(from.Count == 0 ? "无" : string.Join("、", from.Select(x => names[x])))}";
        summary += handover ? "\n接手人：" + picker.Caption : "\n接管：" + (to.Count == 0 ? "无" : string.Join("、", to.Values));
        if (!await Confirm("确认店铺任期变更", summary, "确认办理"))
            return;
        SetBusy(true, "正在保存店铺任期变更…");
        await Api.Change(p, mode.SelectedKey, DayText(day), "", handover ? picker.Id : 0, handover ? from : to.Keys, handover ? [] : from, lifetime.Token);
        await Saved("店铺任期已更新。");
    }

    private async Task Bindings(OaPersonDto p)
    {
        var view = await Api.Bindings(p.Id, lifetime.Token);
        if (!Current)
            return;
        CacheShopLabels(view.Shops);
        var f = Stack(12);
        var visibleList = view.Shops.Where(x => x.Visible).Select(x => x.Label).ToList();
        f.Children.Add(Text("当前可见：" + (visibleList.Count == 0 ? "暂无可见店铺" : string.Join("、", visibleList)), 13, false, true));
        if (!view.Editable)
        {
            await Form("店铺访问范围 · " + p.Name, f, "关闭", readOnly: true, minWidth: 440);
            return;
        }

        var kind = new SegmentedSelect(this, new Dictionary<string, string>
        {
            ["bind"] = "绑定",
            ["unbind"] = "解绑",
            ["move"] = "更换"
        }, "bind");
        f.Children.Add(Labeled("变更类型", kind.View));

        var oldSelect = new ThemedSelect(this, "选择原店铺", searchable: true);
        oldSelect.SetOptions(view.Shops.Where(x => x.Visible).Select(x => KeyValuePair.Create(x.Id, x.Label)), "");
        var oldHost = Labeled("原店铺", oldSelect.View);

        var addSelect = new ThemedSelect(this, "选择新店铺", searchable: true);
        addSelect.SetOptions(view.Shops.Where(x => !x.Visible && x.Selectable).Select(x => KeyValuePair.Create(x.Id, x.Label)), "");
        var addHost = Labeled("新店铺", addSelect.View);

        f.Children.Add(oldHost);
        f.Children.Add(addHost);
        void Display(string k)
        {
            oldHost.Visibility = k == "bind" ? Visibility.Collapsed : Visibility.Visible;
            addHost.Visibility = k == "unbind" ? Visibility.Collapsed : Visibility.Visible;
        }

        kind.SelectionChanged += Display;
        Display("bind");
        if (!await Form("店铺访问范围 · " + p.Name, f, "确认修改", () =>
            kind.SelectedKey != "bind" && !oldSelect.HasSelection ? "请选择原店铺。"
            : kind.SelectedKey != "unbind" && !addSelect.HasSelection ? "请选择新店铺。"
            : null,
            minWidth: 460))
            return;
        SetBusy(true, "正在更新店铺访问范围…");
        await Api.SetBinding(p.Id, view.Version, kind.SelectedKey, kind.SelectedKey == "bind" ? null : oldSelect.SelectedKey, kind.SelectedKey == "unbind" ? null : addSelect.SelectedKey, lifetime.Token);
        await Saved("店铺访问范围已更新。");
    }

    private static nint WindowHandle() => WindowNative.GetWindowHandle(((App)Application.Current).MainWindow);
    private async Task ExportRoster()
    {
        HideBusyIndicatorWhileDialogOpen();
        var picker = new FileSavePicker
        {
            SuggestedFileName = "永箔花名册-" + Today
        };
        picker.FileTypeChoices.Add("Excel 工作簿", new List<string> { ".xlsx" });
        InitializeWithWindow.Initialize(picker, WindowHandle());
        var file = await picker.PickSaveFileAsync();
        if (file == null || !Current)
            return;
        SetBusy(true, "正在导出花名册 Excel…");
        var bytes = await Api.Export(lifetime.Token);
        if (!Current)
            return;
        var temp = Path.Combine(Path.GetDirectoryName(file.Path)!, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, lifetime.Token);
            if (!Current)
                return;
            File.Move(temp, file.Path, true);
            notice.Text = "已导出当前授权范围的花名册。";
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private async Task ImportRoster()
    {
        HideBusyIndicatorWhileDialogOpen();
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".xlsx");
        InitializeWithWindow.Initialize(picker, WindowHandle());
        var file = await picker.PickSingleFileAsync();
        if (file == null || !Current)
            return;
        SetBusy(true, "正在上传并解析花名册文件…");
        ImportResult result;
        await using (var stream = File.OpenRead(file.Path))
        {
            if (stream.Length >= 5 * 1024 * 1024)
                throw new InvalidDataException("回导文件须小于 5 MB。");
            result = await Api.Preview(stream, file.Name, lifetime.Token);
        }

        string? token = result.Token;
        bool applied = false;
        string? uncertain = null;
        while (Current)
        {
            var f = Stack();
            int eligible = result.Items.Count(x => x.Eligible);
            if (uncertain != null)
            {
                var warn = Text(uncertain, 12.5, true);
                warn.Foreground = UiHelpers.Brush(P.Bad);
                f.Children.Add(warn);
            }
            f.Children.Add(Text($"{file.Name}  ·  {result.Items.Count} 行  ·  可办理 {eligible} 行", 14, true));
            var list = new ListView
            {
                Height = 280,
                SelectionMode = ListViewSelectionMode.None
            };
            foreach (var row in result.Items)
            {
                var cell = Stack(3);
                cell.Children.Add(Text($"{row.Sheet}  第 {row.Row} 行   {row.Name}", 13, true));
                cell.Children.Add(Text(string.Join(" · ", new[] { row.Error, row.Failure, row.Change, row.Result switch
                {
                    "applied" => "已更新",
                    "unchanged" => "无变化",
                    _ => row.Status
                } }.Where(x => !string.IsNullOrWhiteSpace(x))), 12.5, false, true));
                if (row.Changes is { } delta)
                {
                    string[] fields = ["previous_name", "new_name", "previous_employee_no", "employee_no", "employment_type", "shop_id", "from", "previous_profile", "profile"];
                    var values = fields.Where(delta.ContainsKey).Select(k => $"{ImportLabels[k]} {delta[k]}");
                    cell.Children.Add(Text(string.Join(" · ", values), 12, false, true));
                }

                list.Items.Add(cell);
            }

            f.Children.Add(list);
            if (token == null || eligible == 0)
            {
                await Form("花名册回导结果", f, "关闭", readOnly: true, minWidth: 500);
                break;
            }

            bool yes = await Form(applied ? "花名册回导结果" : "预览花名册变更", f, applied ? "重试失败行" : "确认回导", minWidth: 500);
            if (!yes)
                break;
            SetBusy(true, "正在确认花名册回导…");
            try
            {
                result = await Api.ConfirmImport(token, lifetime.Token);
                uncertain = null;
                applied = true;
            }
            catch (HttpRequestException e)
            {
                uncertain = "未收到确认结果。可使用同一预览令牌重试：" + Message(e);
                continue;
            }
            catch (TaskCanceledException) when (Current && !lifetime.IsCancellationRequested)
            {
                uncertain = "确认请求超时。请使用同一预览令牌核实结果。";
                continue;
            }

            if (Current)
                await Saved($"本次更新 {result.Count} 行。");
            if (!result.Items.Any(x => !string.IsNullOrWhiteSpace(x.Failure)))
                token = null;
        }
    }

    private static readonly Dictionary<string, string> ImportLabels = new()
    {
        ["previous_name"] = "原姓名",
        ["new_name"] = "新姓名",
        ["previous_employee_no"] = "原工号",
        ["employee_no"] = "工号",
        ["employment_type"] = "用工",
        ["shop_id"] = "店铺",
        ["from"] = "生效日",
        ["previous_profile"] = "原档案",
        ["profile"] = "新档案"
    };
}
