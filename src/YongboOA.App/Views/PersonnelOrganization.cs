using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YongboOA.Core.Api;

namespace YongboOA.App.Views;
public sealed partial class PersonnelView
{
    private async Task NewAccount()
    {
        if (!DirectoryAdmin)
            return;
        var org = await Api.GetOrgOptionsAsync(lifetime.Token);
        if (!Current || org == null)
            return;

        var f = Stack(12);
        var name = MakeInput("姓名", "", 64, "请输入员工姓名");
        var employee = MakeInput("工号（0–9999）", "", 4, "数字工号");
        f.Children.Add(TwoCol(name, employee));

        var username = MakeInput("登录账号", "", 64, "字母或数字");
        var password = new PasswordBox
        {
            Header = "初始密码",
            PlaceholderText = "至少 8 位含字母与数字",
            FontSize = S(13)
        };
        f.Children.Add(TwoCol(username, password));

        var mobile = MakeInput("手机号", "", 32, "11 位手机号");
        var email = MakeInput("邮箱（选填）", "", 128, "name@example.com");
        f.Children.Add(TwoCol(mobile, email));

        var depts = org.Departments.Where(x => x.Enabled && x.Id > 0).ToList();
        var deptLookup = depts.ToDictionary(x => x.Id.ToString());
        Dictionary<string, TeamOption> teamLookup = new();

        var department = new ThemedSelect(this, "选择部门", searchable: depts.Count > 8);
        var team = new ThemedSelect(this, "先选择部门", searchable: true);

        void SyncTeams(string deptKey)
        {
            teamLookup.Clear();
            if (!deptLookup.TryGetValue(deptKey, out var d))
            {
                team.SetOptions([], "");
                return;
            }
            var teams = d.TeamItems.Where(x => x.Enabled && x.Id > 0).ToList();
            teamLookup = teams.ToDictionary(x => x.Id.ToString());
            team.SetOptions(
                teams.Select(t => KeyValuePair.Create(t.Id.ToString(), t.Name)),
                teams.Count == 1 ? teams[0].Id.ToString() : "");
        }

        department.SelectionChanged += SyncTeams;
        department.SetOptions(
            depts.Select(d => KeyValuePair.Create(d.Id.ToString(), d.Name)),
            depts.Count == 1 ? depts[0].Id.ToString() : "");
        if (depts.Count == 1)
            SyncTeams(depts[0].Id.ToString());

        f.Children.Add(TwoCol(Labeled("所属部门", department.View), Labeled("所属小组", team.View)));

        bool validNumber() => int.TryParse(employee.Text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 0 and <= 9999;
        try
        {
            if (!await Form("新增人员账号", f, "创建账号", () =>
                string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(username.Text) ? "请填写姓名和登录账号。"
                : !validNumber() ? "请输入 0–9999 的工号。"
                : string.IsNullOrWhiteSpace(mobile.Text) ? "请填写手机号。"
                : password.Password.Length < 8 || !password.Password.Any(char.IsAsciiLetter) || !password.Password.Any(char.IsAsciiDigit) ? "初始密码至少 8 位，并包含字母和数字。"
                : !deptLookup.ContainsKey(department.SelectedKey) || !teamLookup.ContainsKey(team.SelectedKey) ? "请选择正式部门和小组。"
                : null,
                minWidth: 500))
                return;

            var dept = deptLookup[department.SelectedKey];
            var group = teamLookup[team.SelectedKey];
            SetBusy(true, "正在创建人员账号…");
            var created = await Api.CreateAccount(username.Text.Trim(), int.Parse(employee.Text), name.Text.Trim(), password.Password, mobile.Text.Trim(), email.Text.Trim(), dept, group, lifetime.Token);
            if (!Current)
                return;
            store.SelectedPersonId = created.Id;
            selectedDetailId = created.Id;
            detailSection = "任职异动";
            await Saved("账号已创建。可在任职记录中登记入职。");
        }
        finally
        {
            password.Password = "";
        }
    }

    private async Task ActivatePerson(OaPersonDto person)
    {
        if (!DirectoryAdmin || person.Status != "disabled")
            return;
        if (await Confirm("启用账号 · " + person.Name, "恢复此人员的账号登录，任职状态仍按任职记录办理。", "确认启用"))
        {
            SetBusy(true, "正在启用账号…");
            await Api.Activate(person.Id, lifetime.Token);
            await Saved("账号已启用。");
        }
    }

    private async Task ManageOrg()
    {
        if (!DirectoryAdmin)
            return;
        var f = Stack(12);
        var mode = new SegmentedSelect(this, new Dictionary<string, string>
        {
            ["dept"] = "新增部门",
            ["team"] = "新增小组",
            ["rename"] = "重命名"
        }, "dept");
        f.Children.Add(Labeled("维护方式", mode.View));

        var nodeLookup = new Dictionary<string, OrgNode>();
        var nodeSelect = new ThemedSelect(this, "选择组织", searchable: true);
        var nodeLabel = Text("所属部门", 12.5, true);
        var nodeHost = Stack(4);
        nodeHost.Children.Add(nodeLabel);
        nodeHost.Children.Add(nodeSelect.View);

        void ChoicesForMode(string m)
        {
            nodeLookup.Clear();
            nodeHost.Visibility = m == "dept" ? Visibility.Collapsed : Visibility.Visible;
            nodeLabel.Text = m == "team" ? "所属部门" : "目标组织";
            var items = new List<KeyValuePair<string, string>>();
            string selectedKey = "";
            foreach (var item in nodes.Where(n => m != "team" || n.Kind == "department"))
            {
                var k = $"{item.Kind}:{item.Id}";
                string prefix = item.Kind == "team"
                    ? (nodes.FirstOrDefault(n => n.Kind == "department" && n.Id == item.DepartmentId)?.Name ?? $"部门 #{item.DepartmentId}") + " / "
                    : "";
                items.Add(KeyValuePair.Create(k, prefix + item.Name));
                nodeLookup[k] = item;
                if (Query.Team == item.Id && item.Kind == "team" || Query.Team == null && Query.Department == item.Id && item.Kind == "department")
                    selectedKey = k;
            }
            nodeSelect.SetOptions(items, selectedKey);
        }

        mode.SelectionChanged += ChoicesForMode;
        ChoicesForMode("dept");
        f.Children.Add(nodeHost);
        var name = Field(f, "名称");

        if (!await Form("维护部门与小组", f, "保存", () =>
            string.IsNullOrWhiteSpace(name.Text) ? "请填写组织名称。"
            : mode.SelectedKey != "dept" && !nodeLookup.ContainsKey(nodeSelect.SelectedKey) ? "请选择组织。"
            : null,
            minWidth: 440))
            return;

        nodeLookup.TryGetValue(nodeSelect.SelectedKey, out var org);
        SetBusy(true, "正在更新组织目录…");
        if (mode.SelectedKey == "rename")
            await Api.RenameOrg(org!, name.Text.Trim(), lifetime.Token);
        else
            await Api.CreateOrg(name.Text.Trim(), mode.SelectedKey == "team" ? org!.Id : null, lifetime.Token);
        await Saved("组织目录已更新。");
    }
}
