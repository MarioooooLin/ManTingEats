namespace ManTingEats.Models.Entities;

/// <summary>系統設定（v44.1）：鍵值對。手機點餐金鑰雜湊與版本、暫停開關與自動恢復時間存這裡。</summary>
public sealed class AppSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}
