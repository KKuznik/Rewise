using Microsoft.AspNetCore.Identity;

namespace rewise.Data;

// The owner of all user data (FR-003): every article, question and answer is scoped by its Id.
public sealed class Account : IdentityUser<Guid>
{
}
