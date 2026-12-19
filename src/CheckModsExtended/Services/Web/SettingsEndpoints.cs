using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using OneOf;

namespace CheckModsExtended.Services.Web;

/// <summary>
/// Registers the REST API endpoints for settings management.
/// </summary>
public static class SettingsEndpoints
{
    /// <summary>
    /// Maps the settings endpoints to the provided route group builder.
    /// </summary>
    /// <param name="api">The route group builder.</param>
    public static void MapSettingsEndpoints(RouteGroupBuilder api)
    {
        api.MapGet("/settings", GetSettingsAsync);
        api.MapPost("/settings", PostSettingsAsync);
    }

    private static async Task<IResult> GetSettingsAsync(
        [FromServices] ISettingsService settingsService,
        CancellationToken token
    )
    {
        string settings = await settingsService.GetSettingsAsync(token);
        return Results.Content(settings, "application/json");
    }

    private const int MaxSettingsPayloadLength = 65536;

    private static async Task<IResult> PostSettingsAsync(
        HttpRequest request,
        [FromServices] ISettingsService settingsService,
        CancellationToken token
    )
    {
        if (!request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        if (request.ContentLength is > MaxSettingsPayloadLength * 4)
        {
            return Results.BadRequest(
                new ErrorResponse($"Payload exceeds maximum allowed length of {MaxSettingsPayloadLength} characters.")
            );
        }

        using var reader = new StreamReader(request.Body);
        var buffer = new char[4096];
        var sb = new System.Text.StringBuilder();
        while (true)
        {
            var remainingAllowed = (MaxSettingsPayloadLength + 1) - sb.Length;
            if (remainingAllowed <= 0)
            {
                return Results.BadRequest(
                    new ErrorResponse(
                        $"Payload exceeds maximum allowed length of {MaxSettingsPayloadLength} characters."
                    )
                );
            }

            var toRead = Math.Min(buffer.Length, remainingAllowed);
            var read = await reader.ReadAsync(buffer.AsMemory(0, toRead), token);
            if (read == 0)
            {
                break;
            }

            sb.Append(buffer, 0, read);
            if (sb.Length > MaxSettingsPayloadLength)
            {
                return Results.BadRequest(
                    new ErrorResponse(
                        $"Payload exceeds maximum allowed length of {MaxSettingsPayloadLength} characters."
                    )
                );
            }
        }

        var content = sb.ToString();
        OneOf<string, ApiError> result = await settingsService.UpdateSettingsAsync(content, token);

        return result.Match(
            success => Results.Ok(new MessageResponse(success)),
            apiError => Results.BadRequest(new ErrorResponse(apiError.Message))
        );
    }
}
