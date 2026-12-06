// snippet:start handle_errors op.performSearch
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
try
{
    var search = await client.PerformSearchAsync(["how to make cold brew"]);
    Console.WriteLine($"{search.Id}: {search.Status}");
}
catch (SearchOutcomeUnknownException e)
{
    // The search may exist and be charged: resend with the same terms, options and key.
    Report("outcome unknown", e);
    Console.WriteLine($"Resend with IdempotencyKey {e.IdempotencyKey} before {e.RetryBefore:u}");
}
catch (SearchWaitTimeoutException e)
{
    // Still running: wait again with WaitForSearchAsync; don't perform it again.
    Report($"still running: {e.SearchId}", e);
}
catch (SearchDeletedException e)
{
    Report("deleted while waiting", e);
}
catch (AlsoAsked.ValidationException e)
{
    Report("validation", e);
    foreach (var fieldError in e.FieldErrors)
        Console.WriteLine($"  {fieldError.Field}: {fieldError.Message}");
}
catch (IdempotencyKeyMismatchException e)
{
    Report("key already used for another search", e);
}
catch (RateLimitException e)
{
    Report($"rate limited, retry after {e.RetryAfter}", e);
}
catch (AlsoAsked.AuthenticationException e)
{
    Report("check ALSOASKED_API_KEY", e);
}
catch (InsufficientPlanException e)
{
    Report("plan has no API access", e);
}
catch (InsufficientCreditsException e)
{
    Report("not enough credits", e);
}
catch (BadRequestException e)
{
    Report("bad request", e);
}
catch (NotFoundException e)
{
    Report("not in the search history", e);
}
catch (UnknownEndpointException e)
{
    Report("check the base URL includes /v1.1", e);
}
catch (MethodNotAllowedException e)
{
    Report($"method not allowed; allowed: {e.Allow}", e);
}
catch (ServerException e)
{
    Report("server error", e);
}
catch (ApiException e)
{
    Report($"HTTP {e.StatusCode} {e.ErrorType}", e);
}
catch (UnexpectedResponseException e)
{
    Report($"unexpected HTTP {e.StatusCode} {e.Location}", e);
}
catch (ApiTimeoutException e)
{
    Report("timed out", e);
}
catch (ApiConnectionException e)
{
    Report("no response", e);
}
catch (InvalidArgumentException e)
{
    Report($"invalid {e.Argument}", e);
}
catch (AlsoAsked.ConfigurationException e)
{
    Report("configuration", e);
}
catch (WebhookVerificationException e)
{
    Report($"webhook not verified: {e.Reason}", e);
}
catch (WebhookMalformedBodyException e)
{
    Report("webhook body unusable", e);
}
catch (WebhookBodyTooLargeException e)
{
    Report($"webhook body over {e.MaxBodyBytes} bytes", e);
}
catch (AlsoAskedException e)
{
    // A type added by a later SDK version.
    Report("other", e);
}

static void Report(string what, AlsoAskedException e) =>
    Console.WriteLine(
        $"{what}: {e.Message} (request {e.RequestId}, ray {e.RayId}, retryable {e.Retryable})"
    );
// snippet:end
