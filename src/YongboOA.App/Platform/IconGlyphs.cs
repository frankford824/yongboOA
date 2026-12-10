namespace YongboOA.App.Platform;

/// <summary>
/// Windows 10 (19041+) 与 Windows 11 100% 兼容的 Segoe Fluent Icons / Segoe MDL2 Assets 图标映射表。
/// </summary>
public static class IconGlyphs
{
    public static string FromSymbol(string symbol) => symbol switch
    {
        "home" => "\uE80F",
        "todo" => "\uE73A",
        "img" or "photo" => "\uEB9F",
        "check" or "checkmark" => "\uE73E",
        "people" => "\uE716",
        "coin" or "money" => "\uE8C7",
        "chart" => "\uE9D2",
        "bell" => "\uEA8F",
        "chat" => "\uE8F2",
        "smile" => "\uE76E",
        "search" => "\uE721",
        "panel" => "\uE8A0",
        "focus" => "\uE740",
        "gear" or "settings" => "\uE713",
        "x" or "xmark" => "\uE711",
        "folder" => "\uE8B7",
        "upload" => "\uE898",
        "refresh" => "\uE72C",
        "send" => "\uE724",
        "info" => "\uE946",
        "keyboard" => "\uE765",
        "text" => "\uE8D2",
        "sparkle" or "spark" => "\uE734",
        "chevron.left" => "\uE76B",
        "chevron.right" => "\uE76C",
        "chevron.down" => "\uE70D",
        "list" => "\uE8FD",
        "scale" => "\uE9D9",
        "box" => "\uE7B8",
        "plus" => "\uE710",
        "copy" => "\uE8C8",
        "eye" => "\uE7B3",
        "grid" => "\uE80A",
        "warn" => "\uE7BA",
        "clock" => "\uE81C",
        "doc" or "receipt" => "\uE8A5",
        "zoom" => "\uE8A3",
        "pin" => "\uE718",
        "tray" => "\uE7EE",
        "globe" or "compass" => "\uE774",
        "lock" => "\uE72E",
        "logout" => "\uF3B1",
        "download" => "\uE896",
        "archive" => "\uF012",
        "video" => "\uE714",
        "trash" => "\uE74D",
        "edit" => "\uE70F",
        "up" => "\uE74A",
        "bolt" => "\uE945",
        _ => "\uE8F2"
    };
}
