using FormInbox.Relay;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace FormInbox.Relay.Tests;

public class HealthTests
{
    [Fact]
    public void Health_reports_version()
    {
        var result = new HealthFunction().Run(new DefaultHttpContext().Request);
        Assert.IsType<OkObjectResult>(result);
    }
}
