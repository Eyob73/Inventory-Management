using Inventory_Management.Application.DTOs.SaleItem;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services;

public class SaleItemService : ISaleItemService
{
    private readonly IGenericRepository<SaleItem> _saleItemRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IGenericRepository<ProductVariant>? _variantRepository;

    public SaleItemService(
        IGenericRepository<SaleItem> saleItemRepository,
        IUnitOfWork unitOfWork,
        IGenericRepository<ProductVariant>? variantRepository = null)
    {
        _saleItemRepository = saleItemRepository;
        _unitOfWork = unitOfWork;
        _variantRepository = variantRepository;
    }

    public async Task<SaleItemDto> GetByIdAsync(Guid id)
    {
        var item = await _saleItemRepository.GetByIdAsync(id)
            ?? throw new KeyNotFoundException($"SaleItem with ID {id} not found.");
        return MapToDto(item);
    }

    public async Task<IEnumerable<SaleItemDto>> GetAllAsync()
    {
        var items = await _saleItemRepository.GetAllAsync();
        return items.Select(MapToDto);
    }

    public async Task<SaleItemDto> AddAsync(CreateSaleItemDto dto)
    {
        var variant = await ValidateVariantIfProvidedAsync(dto.ProductId, dto.ProductVariantId);

        var item = new SaleItem
        {
            Id = Guid.NewGuid(),
            ProductId = dto.ProductId,
            ProductVariantId = variant?.Id ?? dto.ProductVariantId,
            VariantName = variant?.Name,
            SKU = variant?.SKU ?? string.Empty,
            Quantity = dto.Quantity,
            UnitPrice = dto.UnitPrice,
            DiscountAmount = dto.DiscountAmount,
            Subtotal = dto.Quantity * dto.UnitPrice,
            TotalPrice = Math.Max(0m, (dto.Quantity * dto.UnitPrice) - dto.DiscountAmount)
        };
        await _saleItemRepository.AddAsync(item);
        await _unitOfWork.SaveChangesAsync();
        return MapToDto(item);
    }

    public async Task<SaleItemDto> UpdateAsync(UpdateSaleItemDto dto)
    {
        var item = await _saleItemRepository.GetByIdAsync(dto.Id)
            ?? throw new KeyNotFoundException($"SaleItem with ID {dto.Id} not found.");

        var variant = await ValidateVariantIfProvidedAsync(dto.ProductId, dto.ProductVariantId);

        item.ProductId = dto.ProductId;
        item.ProductVariantId = variant?.Id ?? dto.ProductVariantId;
        if (variant != null)
        {
            item.VariantName = variant.Name;
            item.SKU = variant.SKU;
        }
        else if (!dto.ProductVariantId.HasValue)
        {
            item.VariantName = null;
        }
        item.Quantity = dto.Quantity;
        item.UnitPrice = dto.UnitPrice;
        item.Subtotal = dto.Quantity * dto.UnitPrice;
        item.TotalPrice = Math.Max(0m, item.Subtotal - item.DiscountAmount);

        await _saleItemRepository.UpdateAsync(item);
        await _unitOfWork.SaveChangesAsync();
        return MapToDto(item);
    }

    private async Task<ProductVariant?> ValidateVariantIfProvidedAsync(Guid productId, Guid? variantId)
    {
        if (!variantId.HasValue || variantId.Value == Guid.Empty || _variantRepository == null)
        {
            return null;
        }

        var variant = await _variantRepository.Query()
            .FirstOrDefaultAsync(v => v.Id == variantId.Value && v.ProductId == productId && !v.IsDeleted)
            ?? throw new KeyNotFoundException($"Variant with ID {variantId} was not found or has been removed.");

        if (!variant.IsActive)
        {
            throw new InvalidOperationException($"Variant '{variant.Name}' is inactive and cannot be sold.");
        }

        return variant;
    }

    public async Task DeleteAsync(Guid id)
    {
        var item = await _saleItemRepository.GetByIdAsync(id)
            ?? throw new KeyNotFoundException($"SaleItem with ID {id} not found.");

        await _saleItemRepository.DeleteAsync(item.Id);
        await _unitOfWork.SaveChangesAsync();
    }

    private static SaleItemDto MapToDto(SaleItem s) => new()
    {
        Id = s.Id,
        TenantId = s.TenantId,
        SaleId = s.SaleId,
        ProductId = s.ProductId,
        ProductName = s.ProductName,
        ProductVariantId = s.ProductVariantId,
        VariantName = s.VariantName,
        SKU = s.SKU,
        Quantity = s.Quantity,
        UnitPrice = s.UnitPrice,
        DiscountAmount = s.DiscountAmount,
        Subtotal = s.Subtotal,
        TotalPrice = s.TotalPrice
    };
}
