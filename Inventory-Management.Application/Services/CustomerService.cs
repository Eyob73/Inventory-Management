using Inventory_Management.Application.DTOs.Customer;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services;

public class CustomerService : ICustomerService
{
    private readonly IGenericRepository<Customer> _customerRepository;
    private readonly ISaleRepository _saleRepository;
    private readonly IUnitOfWork _unitOfWork;

    public CustomerService(
        IGenericRepository<Customer> customerRepository,
        ISaleRepository saleRepository,
        IUnitOfWork unitOfWork)
    {
        _customerRepository = customerRepository;
        _saleRepository = saleRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task<CustomerDetailDto> GetByIdAsync(Guid id)
    {
        var customer = await _customerRepository.GetByIdAsync(id)
            ?? throw new KeyNotFoundException($"Customer with ID {id} not found.");

        var customerSales = await _saleRepository.Query()
            .AsNoTracking()
            .Include(s => s.SaleItems)
            .Where(s => s.CustomerId == id && s.Status != "Cancelled")
            .OrderByDescending(s => s.CreatedAt)
            .Select(fullSale => new CustomerSaleDto
            {
                Id = fullSale.Id,
                SaleNumber = fullSale.SaleNumber,
                CreatedAt = fullSale.CreatedAt,
                TotalAmount = fullSale.TotalAmount,
                PaymentMethod = fullSale.PaymentMethod,
                ItemsCount = fullSale.SaleItems.Count,
                Status = fullSale.Status ?? "Completed",
                Items = fullSale.SaleItems.Select(item => new CustomerSaleItemDto
                {
                    ProductName = item.ProductName,
                    Quantity = item.Quantity,
                    UnitPrice = item.UnitPrice,
                    TotalPrice = item.TotalPrice
                }).ToList()
            })
            .ToListAsync();

        var salesHistory = customerSales;

        return new CustomerDetailDto
        {
            Id = customer.Id,
            TenantId = customer.TenantId,
            Name = customer.Name,
            Email = customer.Email,
            PhoneNumber = customer.PhoneNumber,
            Address = customer.Address,
            IsActive = customer.IsActive,
            CreatedAt = customer.CreatedAt,
            UpdatedAt = customer.UpdatedAt,
            TotalSalesCount = salesHistory.Count,
            TotalSpent = salesHistory.Sum(s => s.TotalAmount),
            SalesHistory = salesHistory
        };
    }

    public async Task<IEnumerable<CustomerDto>> GetAllAsync()
    {
        var customers = await _customerRepository.GetAllAsync();
        var salesStats = await _saleRepository.Query()
            .AsNoTracking()
            .Where(s => s.CustomerId != null && s.Status != "Cancelled")
            .GroupBy(s => s.CustomerId!.Value)
            .Select(g => new { CustomerId = g.Key, Count = g.Count(), Total = g.Sum(s => s.TotalAmount) })
            .ToDictionaryAsync(x => x.CustomerId);

        return customers.Select(c =>
        {
            salesStats.TryGetValue(c.Id, out var stats);
            return new CustomerDto
            {
                Id = c.Id,
                TenantId = c.TenantId,
                Name = c.Name,
                Email = c.Email,
                PhoneNumber = c.PhoneNumber,
                Address = c.Address,
                IsActive = c.IsActive,
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt,
                TotalSalesCount = stats?.Count ?? 0,
                TotalSpent = stats?.Total ?? 0m
            };
        });
    }

    public async Task<CustomerDto> AddAsync(CreateCustomerDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new ArgumentException("Customer name is required.");

        if (string.IsNullOrWhiteSpace(dto.PhoneNumber))
            throw new ArgumentException("Customer phone number is required.");

        var trimmedPhone = dto.PhoneNumber.Trim();
        var lowerPhone = trimmedPhone.ToLower();
        if (await _customerRepository.Query().AsNoTracking()
            .AnyAsync(c => !c.IsDeleted && c.PhoneNumber.Trim().ToLower() == lowerPhone))
        {
            throw new ArgumentException($"A customer with phone number '{trimmedPhone}' already exists.");
        }

        if (!string.IsNullOrWhiteSpace(dto.Email))
        {
            var trimmedEmail = dto.Email.Trim();
            var lowerEmail = trimmedEmail.ToLower();
            if (await _customerRepository.Query().AsNoTracking()
                .AnyAsync(c => !c.IsDeleted && c.Email != null && c.Email.Trim().ToLower() == lowerEmail))
            {
                throw new ArgumentException($"A customer with email address '{trimmedEmail}' already exists.");
            }
        }

        var customer = new Customer
        {
            Id = Guid.NewGuid(),
            Name = dto.Name.Trim(),
            Email = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim(),
            PhoneNumber = dto.PhoneNumber.Trim(),
            Address = dto.Address?.Trim() ?? string.Empty,
            IsActive = dto.IsActive,
            CreatedAt = DateTime.UtcNow
        };

        await _customerRepository.AddAsync(customer);
        try
        {
            await _unitOfWork.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            throw new ArgumentException("A customer with the same phone number or email address already exists.");
        }

        return new CustomerDto
        {
            Id = customer.Id,
            TenantId = customer.TenantId,
            Name = customer.Name,
            Email = customer.Email,
            PhoneNumber = customer.PhoneNumber,
            Address = customer.Address,
            IsActive = customer.IsActive,
            CreatedAt = customer.CreatedAt,
            UpdatedAt = customer.UpdatedAt,
            TotalSalesCount = 0,
            TotalSpent = 0
        };
    }

    public async Task<CustomerDto> UpdateAsync(UpdateCustomerDto dto)
    {
        var customer = await _customerRepository.GetByIdAsync(dto.Id)
            ?? throw new KeyNotFoundException($"Customer with ID {dto.Id} not found.");

        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new ArgumentException("Customer name is required.");

        if (string.IsNullOrWhiteSpace(dto.PhoneNumber))
            throw new ArgumentException("Customer phone number is required.");

        var trimmedPhone = dto.PhoneNumber.Trim();
        var lowerPhone = trimmedPhone.ToLower();
        if (await _customerRepository.Query().AsNoTracking()
            .AnyAsync(c => c.Id != dto.Id && !c.IsDeleted && c.PhoneNumber.Trim().ToLower() == lowerPhone))
        {
            throw new ArgumentException($"Another customer with phone number '{trimmedPhone}' already exists.");
        }

        if (!string.IsNullOrWhiteSpace(dto.Email))
        {
            var trimmedEmail = dto.Email.Trim();
            var lowerEmail = trimmedEmail.ToLower();
            if (await _customerRepository.Query().AsNoTracking()
                .AnyAsync(c => c.Id != dto.Id && !c.IsDeleted && c.Email != null && c.Email.Trim().ToLower() == lowerEmail))
            {
                throw new ArgumentException($"Another customer with email address '{trimmedEmail}' already exists.");
            }
        }

        customer.Name = dto.Name.Trim();
        customer.Email = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim();
        customer.PhoneNumber = dto.PhoneNumber.Trim();
        customer.Address = dto.Address?.Trim() ?? string.Empty;
        customer.IsActive = dto.IsActive;
        customer.UpdatedAt = DateTime.UtcNow;

        await _customerRepository.UpdateAsync(customer);
        try
        {
            await _unitOfWork.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            throw new ArgumentException("Another customer with the same phone number or email address already exists.");
        }

        var salesQuery = _saleRepository.Query()
            .AsNoTracking()
            .Where(s => s.CustomerId == customer.Id && s.Status != "Cancelled");
        var totalSalesCount = await salesQuery.CountAsync();
        var totalSpent = await salesQuery.SumAsync(s => (decimal?)s.TotalAmount) ?? 0m;

        return new CustomerDto
        {
            Id = customer.Id,
            TenantId = customer.TenantId,
            Name = customer.Name,
            Email = customer.Email,
            PhoneNumber = customer.PhoneNumber,
            Address = customer.Address,
            IsActive = customer.IsActive,
            CreatedAt = customer.CreatedAt,
            UpdatedAt = customer.UpdatedAt,
            TotalSalesCount = totalSalesCount,
            TotalSpent = totalSpent
        };
    }

    public async Task DeleteAsync(Guid id)
    {
        var customer = await _customerRepository.GetByIdAsync(id)
            ?? throw new KeyNotFoundException($"Customer with ID {id} not found.");

        var hasSales = await _saleRepository.Query()
            .AsNoTracking()
            .AnyAsync(s => s.CustomerId == id && s.Status != "Cancelled");
        if (hasSales)
        {
            throw new InvalidOperationException($"Cannot delete customer '{customer.Name}' because they have associated sales records. Consider marking the customer as inactive instead.");
        }

        await _customerRepository.SoftDeleteAsync(customer.Id);
        await _unitOfWork.SaveChangesAsync();
    }
}

