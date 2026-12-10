namespace ManTingEats.Services;

/// <summary>
/// 出單／補印失敗的中文說明（v48）：PassPRNT 回傳的是英文訊息，店員看不懂也不知道下一步，
/// 因此依代碼改寫成「哪裡出問題、怎麼處理」。原始代碼與訊息仍由呼叫端寫入日誌，這裡不附英文原文。
/// </summary>
public static class PrintFailureMessage
{
    /// <summary>PassPRNT 代碼 4：連不到印表機。</summary>
    private const string PrinterUnreachableCode = "4";

    public static string For(string? printCode, bool isReprint)
    {
        var prefix = isReprint ? "補印失敗" : "出單失敗";
        var button = isReprint ? "補印出單" : "確認訂單";

        if (printCode == PrinterUnreachableCode)
        {
            return $"{prefix}：連不到印表機。請檢查印表機電源與 USB 線，再按下方「{button}」重印。";
        }

        // 其他代碼（缺紙、蓋子未關等）只附代碼供回報，不附英文原文
        var codeSuffix = string.IsNullOrWhiteSpace(printCode) ? "" : $"（代碼 {printCode}）";
        return $"{prefix}：請檢查紙張、蓋子、電源與 USB 線，再按下方「{button}」重印。{codeSuffix}";
    }
}
