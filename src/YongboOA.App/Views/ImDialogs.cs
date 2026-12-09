using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YongboOA.App.Controls;
using YongboOA.Core.Api;

namespace YongboOA.App.Views;

/// <summary>企业消息弹窗：找同事发起私聊、邀请临时协作人（支持自定义历史起点）、续期与撤销管理。</summary>
public sealed partial class ImView
{
    private ContentDialog CreateStyledDialog(
        string title,
        UIElement content,
        string? primary,
        string? secondary,
        string close,
        DialogSize size = DialogSize.Standard,
        string? subtitle = null,
        string? icon = null,
        bool primaryDanger = false)
    {
        return YongboDialog.Create(
            P,
            XamlRoot,
            title,
            content,
            size: size,
            primaryText: primary,
            secondaryText: secondary,
            closeText: close,
            subtitle: subtitle,
            icon: icon,
            primaryDanger: primaryDanger);
    }

    private async Task PickPerson(bool invite, long first = 0)
    {
        if (!Own || lifetime == null) return;
        var target = selected;
        var token = lifetime.Token;

        var box = new StackPanel { Spacing = 10, MinWidth = 380 };
        var input = new TextBox
        {
            Header = "搜索同事姓名",
            PlaceholderText = "输入姓名关键字…",
            FontSize = S(13)
        };
        box.Children.Add(input);

        var peopleHost = new StackPanel { Spacing = 4 };
        var listScroll = new ScrollViewer
        {
            Height = 190,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = peopleHost
        };
        var listBorder = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(1),
            Background = UiHelpers.Brush(P.Bg),
            Padding = new Thickness(6),
            Child = listScroll
        };
        box.Children.Add(listBorder);

        var hint = new TextBlock
        {
            Text = "输入同事姓名即可实时检索",
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(P.Muted)
        };
        box.Children.Add(hint);

        CalendarDatePicker? dayPicker = null;
        if (invite)
        {
            dayPicker = new CalendarDatePicker
            {
                Header = "授权截止日期（默认 7 天后，发送前可修改）",
                Date = DateTimeOffset.Now.AddDays(7),
                MinDate = DateTimeOffset.Now,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            box.Children.Add(dayPicker);

            box.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = UiHelpers.Brush(P.AccentSoft),
                BorderBrush = UiHelpers.Brush(P.AccentLine),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6),
                Child = new TextBlock
                {
                    Text = first == 0
                        ? "可见起点：从加入时刻开始查看新消息（右键消息可指定更早起点）"
                        : $"可见起点：从消息 #{first}（含）开始共享历史消息",
                    FontSize = S(11.5),
                    Foreground = UiHelpers.Brush(P.AccentFg),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        var dlg = CreateStyledDialog(
            invite ? $"邀请临时协作人 · {target?.Name}" : "找同事发起私聊",
            box,
            invite ? "确认邀请" : "打开私聊",
            null,
            "取消");
        dlg.IsPrimaryButtonEnabled = false;

        ImPerson? chosen = null;
        var generation = 0;

        void RenderCandidateRows(List<ImPerson> candidates)
        {
            peopleHost.Children.Clear();
            foreach (var person in candidates)
            {
                var isSelected = chosen?.Id == person.Id;
                var rowBtn = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(10, 7, 10, 7),
                    Background = isSelected ? UiHelpers.Brush(P.AccentSoft) : UiHelpers.Brush(P.Card),
                    BorderBrush = isSelected ? UiHelpers.Brush(P.AccentLine) : UiHelpers.Brush(P.Line),
                    BorderThickness = new Thickness(1)
                };
                var rowGrid = new Grid { ColumnSpacing = 8 };
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var initial = string.IsNullOrWhiteSpace(person.Name) ? "员" : person.Name.Trim()[0].ToString();
                rowGrid.Children.Add(new Border
                {
                    Width = 26,
                    Height = 26,
                    CornerRadius = new CornerRadius(13),
                    Background = UiHelpers.Brush(P.AccentSoft),
                    Child = new TextBlock
                    {
                        Text = initial,
                        FontSize = S(11.5),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = UiHelpers.Brush(P.AccentFg),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
                var nameTb = new TextBlock
                {
                    Text = person.Name,
                    FontSize = S(13),
                    FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = UiHelpers.Brush(P.Fg),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(nameTb, 1);
                rowGrid.Children.Add(nameTb);

                if (!string.IsNullOrWhiteSpace(person.Status))
                {
                    var st = new TextBlock
                    {
                        Text = person.Status,
                        FontSize = S(11),
                        Foreground = UiHelpers.Brush(P.Muted),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(st, 2);
                    rowGrid.Children.Add(st);
                }

                rowBtn.Content = rowGrid;
                rowBtn.Click += (_, _) =>
                {
                    chosen = person;
                    dlg.IsPrimaryButtonEnabled = true;
                    RenderCandidateRows(candidates);
                };
                peopleHost.Children.Add(rowBtn);
            }
        }

        input.TextChanged += async (_, _) =>
        {
            var now = ++generation;
            var q = input.Text.Trim();
            chosen = null;
            dlg.IsPrimaryButtonEnabled = false;
            peopleHost.Children.Clear();
            if (q.Length == 0) { hint.Text = "输入同事姓名即可实时检索"; return; }

            hint.Text = "正在搜索…";
            try
            {
                await Task.Delay(240, token);
                if (generation != now || !Own) return;
                var people = await api.People(q, token);
                if (generation != now || !Own) return;
                var filtered = people.Where(x => x.Id != identity!.User.Id).ToList();
                RenderCandidateRows(filtered);
                hint.Text = filtered.Count == 0 ? "未找到匹配的在职同事" : $"找到 {filtered.Count} 位同事，点击选中";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (Own && generation == now) hint.Text = ex.Message;
            }
        };

        if (await UiHelpers.ShowDialogSafeAsync(dlg) != ContentDialogResult.Primary || !Own || chosen == null)
        {
            generation++;
            return;
        }
        generation++;

        try
        {
            if (invite && target != null)
            {
                if (dayPicker?.Date is not DateTimeOffset expiry)
                {
                    ShowNotice("请填写授权截止日期", isError: true);
                    return;
                }
                await api.Invite(target.Id, chosen.Id, first, ImClient.EndOfDayLocal(expiry), token);
                ShowNotice($"已邀请 {chosen.Name}，有效期至 {expiry.ToLocalTime():yyyy-MM-dd}");
            }
            else
            {
                var direct = await api.Direct(chosen.Id, token);
                if (!Own) return;
                ApplyConversationList(channels.Where(c => c.Id != direct.Id).Append(direct).ToList(), direct.Id);
            }
            await Sync();
        }
        catch (Exception ex)
        {
            if (Own) ShowNotice(ex.Message, isError: true);
        }
    }

    private async Task Manage()
    {
        if (!Own || selected is not { } conv || lifetime == null) return;
        var token = lifetime.Token;
        try
        {
            var invites = await api.Invitations(conv.Id, token);
            if (!Own) return;

            var body = new StackPanel { Spacing = 10, MinWidth = 420 };
            var rowsPanel = new StackPanel { Spacing = 6 };
            var scroll = new ScrollViewer
            {
                MaxHeight = 260,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = rowsPanel
            };

            ContentDialog? activeDialog = null;
            ImInvite? renewTarget = null;
            ImInvite? revokeTarget = null;
            bool openNewInvite = false;

            if (invites.Count == 0)
            {
                rowsPanel.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(14, 18, 14, 18),
                    Background = UiHelpers.Brush(P.Bg),
                    BorderBrush = UiHelpers.Brush(P.Line),
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock
                    {
                        Text = "当前频道暂无临时协作人。点击下方「邀请新同事」可添加 7 天（可调）临时协作授权。",
                        FontSize = S(12.5),
                        Foreground = UiHelpers.Brush(P.Muted),
                        TextWrapping = TextWrapping.Wrap
                    }
                });
            }
            else
            {
                foreach (var inv in invites)
                {
                    var card = new Border
                    {
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(12, 9, 10, 9),
                        Background = UiHelpers.Brush(P.Bg),
                        BorderBrush = UiHelpers.Brush(P.Line),
                        BorderThickness = new Thickness(1)
                    };
                    var g = new Grid { ColumnSpacing = 8 };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var left = new StackPanel { Spacing = 2 };
                    left.Children.Add(new TextBlock
                    {
                        Text = inv.Name,
                        FontSize = S(13.5),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = UiHelpers.Brush(P.Fg)
                    });
                    var scopeLabel = inv.First > 0 ? $"历史起点 #{inv.First}" : "自加入起";
                    left.Children.Add(new TextBlock
                    {
                        Text = $"{scopeLabel} · 到期 {inv.Expires.ToLocalTime():yyyy-MM-dd HH:mm}",
                        FontSize = S(11.5),
                        Foreground = UiHelpers.Brush(P.Sub)
                    });
                    g.Children.Add(left);

                    var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                    btns.Children.Add(UiHelpers.QuietButton("续期", P, S(11.5), false, () =>
                    {
                        renewTarget = inv;
                        activeDialog?.Hide();
                    }));
                    btns.Children.Add(UiHelpers.DangerButton("撤销", P, S(11.5), () =>
                    {
                        revokeTarget = inv;
                        activeDialog?.Hide();
                    }));
                    Grid.SetColumn(btns, 1);
                    g.Children.Add(btns);

                    card.Child = g;
                    rowsPanel.Children.Add(card);
                }
            }

            body.Children.Add(scroll);
            activeDialog = CreateStyledDialog($"临时协作人 · #{conv.Name}", body, "邀请新同事", null, "关闭");
            var res = await UiHelpers.ShowDialogSafeAsync(activeDialog);
            if (!Own) return;
            if (res == ContentDialogResult.Primary) openNewInvite = true;

            if (openNewInvite)
            {
                await PickPerson(true);
            }
            else if (renewTarget != null)
            {
                await RenewInviteAsync(conv, renewTarget, token);
            }
            else if (revokeTarget != null)
            {
                await api.Revoke(conv.Id, revokeTarget.User, token);
                ShowNotice($"已撤销 {revokeTarget.Name} 的临时协作授权");
                await Sync();
            }
        }
        catch (Exception ex)
        {
            if (Own) ShowNotice(ex.Message, isError: true);
        }
    }

    private async Task RenewInviteAsync(ImConversation conv, ImInvite invite, CancellationToken token)
    {
        var defaultNext = (invite.Expires > DateTimeOffset.Now ? invite.Expires : DateTimeOffset.Now).AddDays(7);
        var stack = new StackPanel { Spacing = 10, MinWidth = 340 };
        stack.Children.Add(new TextBlock
        {
            Text = $"为 {invite.Name} 延长临时协作授权（保留原可见起点 {(invite.First > 0 ? $"#{invite.First}" : "自加入起")}）。",
            FontSize = S(12.5),
            Foreground = UiHelpers.Brush(P.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        var picker = new CalendarDatePicker
        {
            Header = "新的截止日期",
            Date = defaultNext,
            MinDate = DateTimeOffset.Now,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        stack.Children.Add(picker);

        var dlg = CreateStyledDialog($"续期 · {invite.Name}", stack, "保存续期", null, "取消");
        if (await UiHelpers.ShowDialogSafeAsync(dlg) != ContentDialogResult.Primary || !Own) return;
        if (picker.Date is not DateTimeOffset newDate) return;

        await api.Invite(conv.Id, invite.User, invite.First, ImClient.EndOfDayLocal(newDate), token);
        ShowNotice($"已将 {invite.Name} 的授权续期至 {newDate.ToLocalTime():yyyy-MM-dd}");
        await Sync();
    }
}
