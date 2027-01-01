using Xunit;

namespace BrewIoT.Contracts.Tests;

sealed class SessionFactAttribute : FactAttribute
{
    public SessionFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("BREWIOT_EDITOR_API") == null)
            Skip = "Run through scripts/smoke-sessions.py.";
    }
}
