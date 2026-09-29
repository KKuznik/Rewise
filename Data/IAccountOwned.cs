namespace rewise.Data;

// Marks an entity owned by one account. RewiseDbContext scopes every such entity to the
// current account on read (query filter) and on write (SaveChanges); see RewiseDbContext.
public interface IAccountOwned
{
    Guid AccountId { get; set; }
}
