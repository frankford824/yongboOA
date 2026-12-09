using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YongboOA.App.Controls;
using YongboOA.Core.Api;

namespace YongboOA.App.Views;

public sealed partial class ImView
{
    private async Task PickGroupPeople(ImConversation? group = null)
    {
        if (!Own || lifetime == null) return;
        var ct = lifetime.Token;
        var draftKey = Guid.NewGuid().ToString();
        var title = new TextBox { Header = "群名称", PlaceholderText = "例如：新品出图协作", MaxLength = 60 };
        var search = new TextBox { Header = "添加同事", PlaceholderText = "输入同事姓名" };
        var matches = new StackPanel { Spacing = 3 };
        var chosenList = new StackPanel { Spacing = 2 };
        var feedback = new TextBlock { Foreground = UiHelpers.Brush(P.Muted), TextWrapping = TextWrapping.Wrap };
        var draft = new Dictionary<long, ImPerson>();
        var layout = new StackPanel { Spacing = 10 };
        if (group == null) layout.Children.Add(title);
        layout.Children.Add(search);
        layout.Children.Add(new ScrollViewer { Height = 150, Content = matches, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        layout.Children.Add(new ScrollViewer { MaxHeight = 92, Content = chosenList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        layout.Children.Add(feedback);
        var dialog = CreateStyledDialog(group == null ? "新建群聊" : "添加群成员",
            new ScrollViewer { MinWidth = 340, MaxHeight = 440, Content = layout }, group == null ? "创建群聊" : "添加成员", null, "取消");
        dialog.IsPrimaryButtonEnabled = false;

        void UpdateSelection()
        {
            chosenList.Children.Clear();
            foreach (var person in draft.Values)
                chosenList.Children.Add(BuildTinyLink(person.Name + "  ×", () =>
                {
                    draft.Remove(person.Id);
                    UpdateSelection();
                }));
            dialog.IsPrimaryButtonEnabled = draft.Count > 0 && (group != null || !string.IsNullOrWhiteSpace(title.Text));
            feedback.Text = draft.Count == 0 ? "选择至少一位同事" : $"已选 {draft.Count} 人";
        }

        title.TextChanged += (_, _) => UpdateSelection();
        var searchVersion = 0;
        search.TextChanged += async (_, _) =>
        {
            var version = ++searchVersion;
            var q = search.Text.Trim();
            matches.Children.Clear();
            if (q.Length == 0) return;
            try
            {
                await Task.Delay(180, ct);
                if (version != searchVersion) return;
                var result = await api.People(q, ct);
                if (version != searchVersion || !dialog.IsLoaded) return;
                foreach (var p in result.Where(p => p.Id != identity?.User.Id))
                    matches.Children.Add(UiHelpers.QuietButton(p.Name, P, S(12.5), false, () =>
                    {
                        if (draft.Count >= 99 && !draft.ContainsKey(p.Id)) return;
                        draft[p.Id] = p;
                        UpdateSelection();
                    }));
                if (matches.Children.Count == 0)
                    feedback.Text = "没有找到匹配的同事";
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (version == searchVersion) { feedback.Text = e.Message; }
            catch { }
        };
        ImConversation? created = null;
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            var done = e.GetDeferral();
            try
            {
                if (group == null)
                    created = await api.CreateGroup(draftKey, title.Text.Trim(), draft.Keys.ToArray(), ct);
                else
                {
                    foreach (var id in draft.Keys.ToArray())
                    {
                        await api.UpdateGroup(group.Id, "add", ct, id);
                        draft.Remove(id);
                    }
                }
            }
            catch (Exception ex)
            {
                e.Cancel = true;
                UpdateSelection();
                feedback.Text = ex.Message;
            }
            finally { done.Complete(); }
        };
        UpdateSelection();
        if (await UiHelpers.ShowDialogSafeAsync(dialog) == ContentDialogResult.Primary)
        {
            if (created != null)
                ApplyConversationList(channels.Where(item => item.Id != created.Id).Append(created).ToList(), created.Id);
            await Sync();
        }
    }

    private async Task ShowGroup(ImConversation channel)
    {
        if (!Own || lifetime == null) return;
        var ct = lifetime.Token;
        try
        {
            var members = await api.GroupMembers(channel.Id, ct);
            if (!Own || selected?.Id != channel.Id) return;
            (string Action, long Peer) next = ("", 0);
            var layout = new StackPanel { Spacing = 6 };
            var peers = new StackPanel { Spacing = 2 };
            layout.Children.Add(new ScrollViewer { MaxHeight = 285, Content = peers, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var dialog = CreateStyledDialog($"{channel.Name} · {members.Count} 人", layout, null, null, "关闭");
            void Choose(string action, long peer)
            {
                next = (action, peer);
                dialog.Hide();
            }

            foreach (var member in members)
            {
                var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 3, 0, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var suffix = member.Role == "owner" ? " · 群主" : member.Role == "admin" ? " · 管理员" : "";
                row.Children.Add(new TextBlock { Text = member.Name + suffix, VerticalAlignment = VerticalAlignment.Center, FontSize = S(12.5) });
                if (member.Id != identity?.User.Id)
                {
                    var actionButton = BuildTinyLink("更多", () => { });
                    var actions = new MenuFlyout();
                    AddMenuItem(actions, "发私聊", () => Choose("direct", member.Id));
                    if (member.Role != "owner" && channel.CanInvite)
                    {
                        if (member.Role == "member" || channel.Role == "owner")
                            AddMenuItem(actions, "移出群聊", () => Choose("remove", member.Id));
                        if (channel.Role == "owner")
                        {
                            AddMenuItem(actions, member.Role == "admin" ? "取消管理员" : "设为管理员",
                                () => Choose(member.Role == "admin" ? "demote" : "promote", member.Id));
                            AddMenuItem(actions, "转让群主", () => Choose("transfer", member.Id));
                        }
                    }
                    actionButton.Flyout = actions;
                    Grid.SetColumn(actionButton, 1);
                    row.Children.Add(actionButton);
                }
                peers.Children.Add(row);
            }
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (channel.CanInvite)
            {
                tools.Children.Add(BuildTinyLink("添加同事", () => Choose("add", 0)));
                tools.Children.Add(BuildTinyLink("更改群名", () => Choose("rename", 0)));
            }
            if (channel.Role != "owner")
                tools.Children.Add(BuildTinyLink("退出群聊", () => Choose("leave", 0)));
            layout.Children.Add(tools);
            await UiHelpers.ShowDialogSafeAsync(dialog);
            if (!Own || next.Action.Length == 0) return;
            switch (next.Action)
            {
                case "add":
                    await PickGroupPeople(channel);
                    return;
                case "rename":
                    var name = new TextBox { Text = channel.Name, MaxLength = 60 };
                    var rename = CreateStyledDialog("更改群名", name, "保存", null, "取消");
                    if (await UiHelpers.ShowDialogSafeAsync(rename) == ContentDialogResult.Primary)
                        await RunChatAction(() => api.UpdateGroup(channel.Id, "rename", ct, name: name.Text));
                    return;
                case "direct":
                    var direct = await api.Direct(next.Peer, ct);
                    ApplyConversationList(channels.Where(x => x.Id != direct.Id).Append(direct).ToList(), direct.Id);
                    await Sync();
                    return;
                default:
                    var label = next.Action switch
                    {
                        "remove" => "移出群聊",
                        "leave" => "退出群聊",
                        "transfer" => "转让群主",
                        "promote" => "设为管理员",
                        _ => "取消管理员"
                    };
                    var confirm = CreateStyledDialog(label, new TextBlock
                    {
                        Text = next.Action == "remove" || next.Action == "leave"
                            ? "离开后，账号将无法继续查看这个群的历史消息。"
                            : members.FirstOrDefault(m => m.Id == next.Peer)?.Name,
                        TextWrapping = TextWrapping.Wrap
                    }, label, null, "取消");
                    if (await UiHelpers.ShowDialogSafeAsync(confirm) == ContentDialogResult.Primary)
                        await RunChatAction(() => api.UpdateGroup(channel.Id, next.Action, ct, next.Peer));
                    return;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowNotice(e.Message, true); }
    }
}
