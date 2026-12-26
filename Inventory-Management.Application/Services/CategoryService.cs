using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Category;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services;

public class CategoryService : ICategoryService
{
    private readonly IGenericRepository<Category> _categoryRepository;
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IUnitOfWork _unitOfWork;

    public CategoryService(
        IGenericRepository<Category> categoryRepository,
        IGenericRepository<Product> productRepository,
        IUnitOfWork unitOfWork)
    {
        _categoryRepository = categoryRepository;
        _productRepository = productRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task<CategoryDetailDto> GetByIdAsync(Guid id)
    {
        var category = await _categoryRepository.GetByIdAsync(id)
            ?? throw new KeyNotFoundException($"Category with ID {id} not found.");

        var categoryProducts = await _productRepository.Query()
            .AsNoTracking()
            .Include(p => p.Variants.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.VariantAttributeValues.Where(l => !l.IsDeleted))
                    .ThenInclude(l => l.VariantAttributeValue!)
                        .ThenInclude(val => val.VariantAttribute)
            .Where(p => p.CategoryId == id && !p.IsDeleted)
            .ToListAsync();

        var mappedProducts = categoryProducts
            .Select(p => ProductDtoMapper.MapProduct(p))
            .ToList();

        return new CategoryDetailDto
        {
            Id = category.Id,
            TenantId = category.TenantId,
            Name = category.Name,
            Description = category.Description,
            IsActive = category.IsActive,
            ProductCount = mappedProducts.Count,
            CreatedAt = category.CreatedAt,
            Products = mappedProducts
        };
    }

    public async Task<IEnumerable<CategoryDto>> GetAllAsync()
    {
        var categories = await _categoryRepository.GetAllAsync();
        var productCountMap = await _productRepository.Query()
            .AsNoTracking()
            .Where(p => !p.IsDeleted)
            .GroupBy(p => p.CategoryId)
            .Select(g => new { CategoryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CategoryId, x => x.Count);

        return categories.Select(c => MapToDto(c, productCountMap.GetValueOrDefault(c.Id, 0)));
    }

    public async Task<CategoryDto> AddAsync(CreateCategoryDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            throw new ArgumentException("Category name is required.");
        }

        var trimmedName = dto.Name.Trim();
        var lowerName = trimmedName.ToLower();
        if (await _categoryRepository.Query().AsNoTracking().AnyAsync(c => c.Name.ToLower() == lowerName))
        {
            throw new InvalidOperationException($"A category with the name '{trimmedName}' already exists.");
        }

        var category = new Category
        {
            Id = Guid.NewGuid(),
            Name = dto.Name.Trim(),
            Description = dto.Description?.Trim() ?? string.Empty,
            IsActive = dto.IsActive,
            CreatedAt = DateTime.UtcNow
        };

        await _categoryRepository.AddAsync(category);
        try
        {
            await _unitOfWork.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            throw new InvalidOperationException($"A category with the name '{category.Name}' already exists.");
        }

        return MapToDto(category, 0);
    }

    public async Task<CategoryDto> UpdateAsync(UpdateCategoryDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            throw new ArgumentException("Category name is required.");
        }

        var category = await _categoryRepository.GetByIdAsync(dto.Id)
            ?? throw new KeyNotFoundException($"Category with ID {dto.Id} not found.");

        var trimmedName = dto.Name.Trim();
        var lowerName = trimmedName.ToLower();
        if (await _categoryRepository.Query().AsNoTracking().AnyAsync(c => c.Id != dto.Id && c.Name.ToLower() == lowerName))
        {
            throw new InvalidOperationException($"Another category with the name '{trimmedName}' already exists.");
        }

        category.Name = dto.Name.Trim();
        category.Description = dto.Description?.Trim() ?? string.Empty;
        category.IsActive = dto.IsActive;

        await _categoryRepository.UpdateAsync(category);
        try
        {
            await _unitOfWork.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            throw new InvalidOperationException($"Another category with the name '{category.Name}' already exists.");
        }

        int count = await _productRepository.Query()
            .AsNoTracking()
            .CountAsync(p => p.CategoryId == dto.Id && !p.IsDeleted);

        return MapToDto(category, count);
    }

    public async Task DeleteAsync(Guid id)
    {
        var category = await _categoryRepository.GetByIdAsync(id)
            ?? throw new KeyNotFoundException($"Category with ID {id} not found.");

        var hasProducts = await _productRepository.Query()
            .AsNoTracking()
            .AnyAsync(p => p.CategoryId == id && !p.IsDeleted);

        if (hasProducts)
        {
            throw new InvalidOperationException($"Cannot delete category '{category.Name}' because it has active products assigned to it.");
        }

        await _categoryRepository.DeleteAsync(category.Id);
        await _unitOfWork.SaveChangesAsync();
    }

    private static CategoryDto MapToDto(Category c, int productCount) => new()
    {
        Id = c.Id,
        TenantId = c.TenantId,
        Name = c.Name,
        Description = c.Description,
        IsActive = c.IsActive,
        ProductCount = productCount,
        CreatedAt = c.CreatedAt
    };
}
