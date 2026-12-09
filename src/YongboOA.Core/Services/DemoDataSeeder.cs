using YongboOA.Core.Models;

namespace YongboOA.Core.Services;

/// <summary>与「永箔OA-双端桌面交互原型」100% 一致的业务演示数据种子。</summary>
public static class DemoDataSeeder
{
    public static WorkspaceSnapshot CreateInitialSnapshot() => new()
    {
        Tasks =
        [
            new DesignTask { Id = "RW-1203-0068", Title = "山野集市 · 春季主视觉", Shop = "山野旗舰店", Assignee = "林禾", State = "待审核", DueLabel = "14:30", Version = 4, SpecIndex = 1 },
            new DesignTask { Id = "RW-1203-0069", Title = "花间来信 · 婚礼迎宾牌", Shop = "花间设计店", Assignee = "沈青", State = "设计中", DueLabel = "15:00", Version = 3, SpecIndex = 0 },
            new DesignTask { Id = "RW-1203-0071", Title = "海岸假日 · 橱窗海报", Shop = "山野旗舰店", Assignee = "林禾", State = "已退回", DueLabel = "明天", Version = 2, SpecIndex = 0 },
            new DesignTask { Id = "RW-1203-0072", Title = "果子商店 · 开业门头", Shop = "花间设计店", Assignee = "沈青", State = "已完成", DueLabel = "昨天", Version = 6, SpecIndex = 2 },
            new DesignTask { Id = "RW-1203-0074", Title = "春日花房 · 桌面台卡", Shop = "山野旗舰店", Assignee = "林禾", State = "设计中", DueLabel = "16:20", Version = 1, SpecIndex = 2 },
            new DesignTask { Id = "RW-1203-0075", Title = "周末去野 · 露营指引牌", Shop = "漫游工作室", Assignee = "陈安", State = "待审核", DueLabel = "明天", Version = 3, SpecIndex = 1 }
        ],
        Threads = new Dictionary<string, List<ThreadMessage>>
        {
            ["RW-1203-0068"] =
            [
                new ThreadMessage { Kind = MessageKind.Version, Author = "林禾", Role = "设计", Text = "提交 v4。主标题和辅标都按上次意见拉开了。", Anchor = "v4 · 80×100 cm", Time = "14:02" },
                new ThreadMessage { Kind = MessageKind.Note, Author = "沈青", Role = "审核", Text = "第二张图的标题压进出血了。安全区收到 12mm，红日不要裁切。", Anchor = "v4 · 80×100 cm · 图2", Time = "14:12" },
                new ThreadMessage { Kind = MessageKind.Note, Author = "林禾", Role = "设计", Text = "收到。我按图2单独出一版，不带动另外两张。", Anchor = "v4 · 80×100 cm · 图2", Time = "14:18" }
            ],
            ["RW-1203-0071"] =
            [
                new ThreadMessage { Kind = MessageKind.Version, Author = "林禾", Role = "设计", Text = "提交 v2 橱窗主海报与副图裁切稿。", Anchor = "v2 · 60×80 cm", Time = "昨天" },
                new ThreadMessage { Kind = MessageKind.Note, Author = "沈青", Role = "审核", Text = "图1 海岸线色阶偏暗，门头灯箱打光后会发灰，请提亮 10%。", Anchor = "v2 · 60×80 cm · 图1", Time = "昨天" }
            ]
        },
        Bills =
        [
            new ApprovalBill { Id = "F-1203-018", Title = "客户打样差旅", Applicant = "陈安", Amount = "486.00", State = "待审批", Note = "现场核对山野集市春季主视觉特种纸样" },
            new ApprovalBill { Id = "F-1202-012", Title = "十二月纸材采购", Applicant = "林禾", Amount = "2,760.00", State = "待付款", Note = "300g 艺术棉纸与哑膜打样备料" },
            new ApprovalBill { Id = "F-1201-006", Title = "样品快递", Applicant = "沈青", Amount = "96.00", State = "已付款", Note = "寄往花间设计店门头样稿" }
        ],
        Uploads =
        [
            new UploadItem { Name = "主视觉-v4.psd", Size = "24.2 MB", Progress = 100, State = "完成" },
            new UploadItem { Name = "橱窗-图2.tif", Size = "48.6 MB", Progress = 36, State = "上传中" },
            new UploadItem { Name = "门头刀版.ai", Size = "11.4 MB", Progress = 22, State = "失败" }
        ],
        Notifications =
        [
            new NotificationItem { Id = "n1", Title = "橱窗海报被退回", Subtitle = "海岸假日 · v2 · 图1", State = "已退回", TargetModule = OaModule.Tasks, TargetTaskIndex = 2, IsRead = false },
            new NotificationItem { Id = "n2", Title = "差旅报销待审批", Subtitle = "陈安 · ¥486.00 不在此预览给无关的人", State = "待审核", TargetModule = OaModule.Approve, TargetTaskIndex = 0, IsRead = false },
            new NotificationItem { Id = "n3", Title = "图2 有一条新意见", Subtitle = "山野集市 · v4 · 80×100 cm", State = "设计中", TargetModule = OaModule.Tasks, TargetTaskIndex = 0, IsRead = true }
        ]
    };

    public static IReadOnlyList<PersonRecord> People { get; } =
    [
        new("林禾", "0068", "设计一组", "设计师", "山野旗舰店"),
        new("沈青", "0072", "设计二组", "审核", "花间设计店"),
        new("陈安", "0081", "运营一组", "运营", "漫游工作室"),
        new("周宁", "0090", "财务", "出纳", "总部")
    ];

    public static IReadOnlyList<SettlementRow> Settlements { get; } =
    [
        new("林禾", "设计", "42", "¥186.00", "¥7,812.00", "待复核"),
        new("沈青", "审核", "18", "¥64.00", "¥1,152.00", "已确认"),
        new("陈安", "运营", "—", "—", "—", "无计件")
    ];

    public static IReadOnlyList<SalesPoint> SalesTrend { get; } =
    [
        new("12/01", 26, "¥2,140", 0),
        new("12/02", 34, "¥2,680", 1),
        new("12/03", 30, "¥2,410", 2),
        new("12/04", 49, "¥3,290", 0),
        new("12/05", 43, "¥3,050", 3),
        new("12/06", 59, "¥3,640", 4),
        new("12/07", 51, "¥3,380", 1),
        new("12/08", 68, "¥3,890", 5),
        new("12/09", 56, "¥3,460", 2),
        new("12/10", 85, "¥4,120", 0),
        new("12/11", 72, "¥3,680", 3),
        new("12/12", 92, "¥4,120", 0)
    ];

    public static IReadOnlyList<TaskFileEntry> FilesForTask(DesignTask task) =>
    [
        new("PSD", "主视觉.psd", "18.6 MB", "完成"),
        new("TIF", "图2-修改.tif", "48.6 MB", "上传中"),
        new("AI", "刀版.ai", "6.8 MB", "完成")
    ];

    public static IReadOnlyList<UploadItem> CreateDemoBatch() =>
    [
        new UploadItem { Name = "春季主视觉-终稿.psd", Size = "32.4 MB", Progress = 6, State = "上传中", FailAt = 0 },
        new UploadItem { Name = "图2-安全区.tif", Size = "51.0 MB", Progress = 6, State = "上传中", FailAt = 28 },
        new UploadItem { Name = "台卡出血.pdf", Size = "4.2 MB", Progress = 6, State = "上传中", FailAt = 0 },
        new UploadItem { Name = "刀模-门头.ai", Size = "9.8 MB", Progress = 6, State = "上传中", FailAt = 0 }
    ];
}
