using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace FormInbox.Relay.Intake;

public sealed class IntakeFunction(IntakeHandler handler)
{
    [Function("Intake")]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "f/{formKey}")] HttpRequest request,
        string formKey,
        CancellationToken ct)
        => await handler.HandleAsync(request, formKey, ct);
}
