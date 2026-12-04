namespace ManTingEats.Services;

/// <summary>選填文字欄位的整理（v40）：去掉前後空白，只有空白時存成 null，避免空白備註印在出單或列表上。</summary>
public static class TextInput
{
    public static string? Clean(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
