using ManTingEats.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace ManTingEats.Tests;

public sealed class AntiforgeryFailureFilterTests
{
    private static ResultExecutingContext Execute(string path, string query, IActionResult result)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = "POST";
        httpContext.Request.Path = path;
        httpContext.Request.QueryString = new QueryString(query);
        var context = new ResultExecutingContext(
            new ActionContext(httpContext, new RouteData(), new ActionDescriptor()), [], result, controller: new object());
        var tempDataFactory = new TempDataDictionaryFactory(new OrderControllerTestHost.NullTempDataProvider());
        new AntiforgeryFailureFilter(tempDataFactory).OnResultExecuting(context);
        return context;
    }

    [Fact]
    public void LoginFailure_RedirectsToFreshLoginKeepingReturnUrl()
    {
        // 實際案例（v38）：舊的登入頁網址送出時防偽驗證失敗，原本顯示空白 400
        var context = Execute("/Account/Login", "?returnUrl=%2F", new AntiforgeryValidationFailedResult());

        Assert.Equal("/Account/Login?returnUrl=%2F", Assert.IsType<RedirectResult>(context.Result).Url);
    }

    [Fact]
    public void OtherFormFailure_ShowsPageExpired()
    {
        var context = Execute("/Order/Checkout/5", "", new AntiforgeryValidationFailedResult());

        var view = Assert.IsType<ViewResult>(context.Result);
        Assert.Equal(("PageExpired", (int?)400), (view.ViewName, view.StatusCode));
    }

    [Fact]
    public void OtherResults_Untouched()
    {
        var original = new OkResult();
        Assert.Same(original, Execute("/Account/Login", "", original).Result);
    }
}
