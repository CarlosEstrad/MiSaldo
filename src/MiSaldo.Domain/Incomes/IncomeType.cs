namespace MiSaldo.Domain.Incomes;

/// <summary>
/// What kind of income it is (RF-ING-01). The list accepted for F1; more values
/// can be added later without touching the incomes already stored.
/// </summary>
public enum IncomeType
{
    Salary,
    Fees,
    OwnBusiness,
    Investment,
    Gift,
    Other,
}
