using StoreOrderIntake.Domain.Configuration;

namespace StoreOrderIntake.Application.Abstractions;

public interface ICapacityResolver
{
    CapacityLimit Resolve(string storeId, DateOnly shipDate);
}
