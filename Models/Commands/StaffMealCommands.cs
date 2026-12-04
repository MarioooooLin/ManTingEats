namespace ManTingEats.Models.Commands;

/// <summary>員工餐上限（v41）：一餐吃不了這麼多，超過多半是誤觸或竄改；前端同步擋，後端再檢查。</summary>
public static class StaffMealLimits
{
    public const int MaxLines = 20;
    public const int MaxQuantity = 20;
}

public sealed record StaffMealLine(int MenuItemId, int Quantity);

/// <summary>員工餐送出（v41）：只有品項與份數，不出單所以沒有辣度、加料、備註，也不帶價格。</summary>
public sealed record CreateStaffMealCommand(List<StaffMealLine>? Items);

/// <summary>日結頁的員工餐成本（v42）；Cost 空白代表這次不填，維持原狀。</summary>
public sealed record StaffMealCostInput(int StaffMealId, decimal? Cost);
