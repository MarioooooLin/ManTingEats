using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Core.Infrastructure;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace ManTingEats.Services;

/// <summary>
/// 防偽驗證失敗時不再只回一片空白的 400（v38）。
/// 常見情境：頁面放太久、瀏覽器重開後還原分頁、或系統剛更新，頁面上的防偽 token 與瀏覽器 Cookie 對不上；
/// 店員看到 400 會以為系統壞掉（實際案例：從舊的登入頁網址登入一直 400，刪掉網址參數重開才進得去）。
/// 登入頁直接導回新的登入頁（保留 returnUrl）請使用者再輸入一次；其他表單顯示「頁面已過期」說明頁。
/// 只改變失敗後的呈現，驗證本身不放寬：送出的資料一律不處理。
/// IAlwaysRunResultFilter 才會在 [ValidateAntiForgeryToken]（授權篩選器）擋下請求時仍被執行。
/// </summary>
public sealed class AntiforgeryFailureFilter : IAlwaysRunResultFilter
{
    private readonly ITempDataDictionaryFactory _tempDataFactory;

    public AntiforgeryFailureFilter(ITempDataDictionaryFactory tempDataFactory)
    {
        _tempDataFactory = tempDataFactory;
    }

    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not IAntiforgeryValidationFailedResult)
        {
            return;
        }

        var request = context.HttpContext.Request;
        if (request.Path.StartsWithSegments("/Account/Login", StringComparison.OrdinalIgnoreCase))
        {
            var tempData = _tempDataFactory.GetTempData(context.HttpContext);
            tempData["Warning"] = "登入頁已過期（可能放太久或系統剛更新），請再輸入一次帳號密碼。";
            // 授權篩選器擋下時，負責自動儲存 TempData 的資源篩選器還沒執行，需自行儲存提示才會帶到下一頁
            tempData.Save();
            context.Result = new RedirectResult(request.Path + request.QueryString);
            return;
        }

        context.Result = new ViewResult
        {
            ViewName = "PageExpired",
            StatusCode = StatusCodes.Status400BadRequest
        };
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
