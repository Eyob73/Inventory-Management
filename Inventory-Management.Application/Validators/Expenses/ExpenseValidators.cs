using FluentValidation;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Domain.Enums;

namespace Inventory_Management.Application.Validators.Expenses;

public class CreateExpenseValidator : AbstractValidator<CreateExpenseDto>
{
    public CreateExpenseValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty().WithMessage("Expense title is required.")
            .MaximumLength(200).WithMessage("Expense title cannot exceed 200 characters.");

        RuleFor(x => x.Amount)
            .GreaterThan(0).WithMessage("Expense amount must be greater than zero.")
            .LessThanOrEqualTo(999_999_999_999.99m).WithMessage("Expense amount is out of supported range.");

        RuleFor(x => x.ExpenseDate)
            .NotEqual(default(DateTime)).WithMessage("Expense date is required.");

        RuleFor(x => x.Status)
            .IsInEnum().WithMessage("Expense status must be Paid or Unpaid.");

        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.PaymentReference).MaximumLength(150);
        RuleFor(x => x.PaidTo).MaximumLength(200);
        RuleFor(x => x.VendorName).MaximumLength(200);
        RuleFor(x => x.Notes).MaximumLength(2000);
        RuleFor(x => x.IdempotencyKey).MaximumLength(120);
    }
}

public class UpdateExpenseValidator : AbstractValidator<UpdateExpenseDto>
{
    public UpdateExpenseValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty().WithMessage("Expense title is required.")
            .MaximumLength(200).WithMessage("Expense title cannot exceed 200 characters.");

        RuleFor(x => x.Amount)
            .GreaterThan(0).WithMessage("Expense amount must be greater than zero.")
            .LessThanOrEqualTo(999_999_999_999.99m).WithMessage("Expense amount is out of supported range.");

        RuleFor(x => x.ExpenseDate)
            .NotEqual(default(DateTime)).WithMessage("Expense date is required.");

        RuleFor(x => x.Status)
            .IsInEnum().WithMessage("Expense status must be Paid or Unpaid.");

        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.PaymentReference).MaximumLength(150);
        RuleFor(x => x.PaidTo).MaximumLength(200);
        RuleFor(x => x.VendorName).MaximumLength(200);
        RuleFor(x => x.Notes).MaximumLength(2000);
    }
}

public class SaveExpenseCategoryValidator : AbstractValidator<SaveExpenseCategoryDto>
{
    public SaveExpenseCategoryValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Category name is required.")
            .MaximumLength(100).WithMessage("Category name cannot exceed 100 characters.");
        RuleFor(x => x.Description).MaximumLength(500);
        RuleFor(x => x.Icon).MaximumLength(60);
        RuleFor(x => x.Color).MaximumLength(20);
    }
}

public class SaveExpensePaymentMethodValidator : AbstractValidator<SaveExpensePaymentMethodDto>
{
    public SaveExpensePaymentMethodValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Payment method name is required.")
            .MaximumLength(100).WithMessage("Payment method name cannot exceed 100 characters.");
        RuleFor(x => x.Code).MaximumLength(50);
        RuleFor(x => x.Description).MaximumLength(500);
        RuleFor(x => x.Icon).MaximumLength(60);
    }
}

public class SaveRecurringExpenseValidator : AbstractValidator<SaveRecurringExpenseDto>
{
    public SaveRecurringExpenseValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty().WithMessage("Recurring expense title is required.")
            .MaximumLength(200);
        RuleFor(x => x.ExpectedAmount)
            .GreaterThan(0).WithMessage("Expected amount must be greater than zero.")
            .LessThanOrEqualTo(999_999_999_999.99m);
        RuleFor(x => x.IntervalCount)
            .InclusiveBetween(1, 365).WithMessage("Interval count must be between 1 and 365.");
        RuleFor(x => x.Frequency)
            .IsInEnum().WithMessage("Invalid recurrence frequency.");
        RuleFor(x => x.CustomIntervalDays)
            .NotNull().When(x => x.Frequency == RecurrenceFrequency.Custom)
            .WithMessage("Custom interval days is required for custom recurrence frequency.");
        RuleFor(x => x.CustomIntervalDays)
            .InclusiveBetween(1, 3650).When(x => x.CustomIntervalDays.HasValue)
            .WithMessage("Custom interval days must be between 1 and 3650.");
        RuleFor(x => x.EndDate)
            .GreaterThanOrEqualTo(x => x.StartDate).When(x => x.EndDate.HasValue)
            .WithMessage("End date cannot be earlier than start date.");
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.PaidTo).MaximumLength(200);
        RuleFor(x => x.VendorName).MaximumLength(200);
        RuleFor(x => x.Notes).MaximumLength(2000);
    }
}

public class SaveExpenseBudgetValidator : AbstractValidator<SaveExpenseBudgetDto>
{
    public SaveExpenseBudgetValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Budget name is required.")
            .MaximumLength(150);
        RuleFor(x => x.Amount)
            .GreaterThan(0).WithMessage("Budget amount must be greater than zero.")
            .LessThanOrEqualTo(999_999_999_999.99m);
        RuleFor(x => x.PeriodType)
            .IsInEnum().WithMessage("Invalid budget period type.");
        RuleFor(x => x.EndDate)
            .GreaterThanOrEqualTo(x => x.StartDate)
            .WithMessage("Budget end date cannot be earlier than start date.");
        RuleFor(x => x.WarningThresholdPercent)
            .InclusiveBetween(1m, 99m).When(x => x.WarningThresholdPercent.HasValue);
        RuleFor(x => x.CriticalThresholdPercent)
            .InclusiveBetween(2m, 100m).When(x => x.CriticalThresholdPercent.HasValue);
        RuleFor(x => x)
            .Must(x => !x.WarningThresholdPercent.HasValue || !x.CriticalThresholdPercent.HasValue || x.WarningThresholdPercent < x.CriticalThresholdPercent)
            .WithMessage("Warning threshold must be less than critical threshold.");
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

public class UpdateExpenseSettingsValidator : AbstractValidator<UpdateExpenseSettingsDto>
{
    public UpdateExpenseSettingsValidator()
    {
        RuleFor(x => x.CurrencyCode).NotEmpty().MaximumLength(10);
        RuleFor(x => x.DefaultWarningThresholdPercent).InclusiveBetween(1m, 99m);
        RuleFor(x => x.DefaultCriticalThresholdPercent).InclusiveBetween(2m, 100m);
        RuleFor(x => x)
            .Must(x => x.DefaultWarningThresholdPercent < x.DefaultCriticalThresholdPercent)
            .WithMessage("Default warning threshold must be less than critical threshold.");
        RuleFor(x => x.MaxAttachmentSizeMb).InclusiveBetween(1, 50);
        RuleFor(x => x.FiscalYearStartMonth).InclusiveBetween(1, 12);
        RuleFor(x => x.RequireReceiptAboveAmount)
            .GreaterThan(0).When(x => x.RequireReceiptAboveAmount.HasValue);
    }
}

