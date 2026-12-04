namespace ManTingEats.Models.Enums;

public enum ExpenseCategory
{
    Ingredients,
    Utilities,
    Rent,
    Payroll,
    Equipment,
    Other,
    // 員工餐（v41）：只由員工餐填成本時自動產生，手動新增支出選不到；加在最後，既有資料的數值不變
    StaffMeal
}
