using ApiGateway.Data;
using ApiGateway.Models;
using ApiGateway.Services;
using AutoMapper;
using FitFlow.Interview.Grpc.Contracts;
using Grpc.Core;

namespace ApiGateway.Endpoints;

/// <summary>
/// Registers the FitFlow REST facade endpoints exposed by ApiGateway.
/// </summary>
public static class FitFlowEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Adds public health metadata, current-user, and user-owned interview endpoints to the route table.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder that receives the FitFlow routes.</param>
    /// <returns>The same route builder so startup code can continue chaining route registrations.</returns>
    public static IEndpointRouteBuilder MapFitFlowApiGatewayEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/", GetServiceStatus)
            .WithName("GetServiceStatus")
            .Produces<ServiceStatusDto>();

        endpoints.MapGet("/me", GetCurrentUserAsync)
            .WithName("GetCurrentUser")
            .RequireAuthorization()
            .Produces<CurrentUserDto>()
            .Produces(StatusCodes.Status401Unauthorized);

        endpoints.MapGet("/my-interview", GetMyInterviewAsync)
            .WithName("GetMyInterview")
            .RequireAuthorization()
            .Produces<MyInterviewDisplayDto>()
            .Produces<ErrorDto>(StatusCodes.Status400BadRequest)
            .Produces<ErrorDto>(StatusCodes.Status404NotFound)
            .Produces<ErrorDto>(StatusCodes.Status502BadGateway)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(499);

        endpoints.MapPost("/my-interview/answers", PostMyInterviewAnswerAsync)
            .WithName("PostMyInterviewAnswer")
            .RequireAuthorization()
            .Produces<FormElementDto>()
            .Produces<ErrorDto>(StatusCodes.Status400BadRequest)
            .Produces<ErrorDto>(StatusCodes.Status404NotFound)
            .Produces<ErrorDto>(StatusCodes.Status502BadGateway)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(499);

        return endpoints;
    }

    /// <summary>
    /// Returns a small public status payload confirming that ApiGateway is reachable.
    /// </summary>
    /// <returns>A successful HTTP response containing the ApiGateway service name.</returns>
    private static IResult GetServiceStatus()
    {
        return Results.Ok(new ServiceStatusDto("FitFlow ApiGateway"));
    }

    /// <summary>
    /// Loads or creates the local user represented by the authenticated Keycloak token.
    /// </summary>
    /// <param name="currentUserService">The service that synchronizes Keycloak claims into the local user table.</param>
    /// <param name="httpContext">The current HTTP context containing the authenticated principal.</param>
    /// <param name="cancellationToken">The cancellation token for the request.</param>
    /// <returns>A successful HTTP response containing the current local user profile.</returns>
    private static async Task<IResult> GetCurrentUserAsync(
        CurrentUserService currentUserService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var user = await currentUserService.GetOrCreateAsync(httpContext.User, cancellationToken);
        return Results.Ok(
            new CurrentUserDto
            {
                Id = user.Id,
                Email = user.Email,
                FirstName = user.FirstName,
                LastName = user.LastName,
                HasInterview = user.CurrentInterviewId is not null,
            });
    }

    /// <summary>
    /// Loads the authenticated user's interview, creating the one allowed interview when it does not exist yet.
    /// </summary>
    /// <param name="client">The generated gRPC client used to call InterviewService.</param>
    /// <param name="currentUserService">The service that resolves the authenticated local user.</param>
    /// <param name="dbContext">The ApiGateway database context used to persist the user's interview ownership link.</param>
    /// <param name="mapper">The AutoMapper instance that maps generated gRPC models to REST DTOs.</param>
    /// <param name="httpContext">The current HTTP context containing the authenticated principal.</param>
    /// <param name="cancellationToken">The cancellation token for the request.</param>
    /// <returns>A successful HTTP response containing an interview display without the hidden interview id.</returns>
    private static async Task<IResult> GetMyInterviewAsync(
        InterviewGateway.InterviewGatewayClient client,
        CurrentUserService currentUserService,
        ApiGatewayDbContext dbContext,
        IMapper mapper,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var user = await currentUserService.GetOrCreateAsync(httpContext.User, cancellationToken);

        try
        {
            InterviewDisplay display;
            if (user.CurrentInterviewId is null)
            {
                var created = await client.CreateNewInterviewAsync(
                    new CreateNewInterviewRequest(),
                    cancellationToken: cancellationToken);
                display = created.InterviewDisplay;
                user.CurrentInterviewId = Guid.Parse(display.Id);
                user.UpdatedAt = DateTimeOffset.UtcNow;
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            else
            {
                var existing = await client.GetInterviewDisplayAsync(
                    new GetInterviewDisplayRequest { Id = user.CurrentInterviewId.Value.ToString("D") },
                    cancellationToken: cancellationToken);
                display = existing.InterviewDisplay;
            }

            return Results.Ok(HideInterviewId(mapper.Map<InterviewDisplayDto>(display)));
        }
        catch (RpcException exception)
        {
            return GrpcErrors.ToResult(exception);
        }
    }

    /// <summary>
    /// Submits an answer to the authenticated user's stored interview and returns the next form element.
    /// </summary>
    /// <param name="answer">The answer payload for the current interview question.</param>
    /// <param name="client">The generated gRPC client used to call InterviewService.</param>
    /// <param name="currentUserService">The service that resolves the authenticated local user.</param>
    /// <param name="mapper">The AutoMapper instance that maps REST DTOs to gRPC models and back.</param>
    /// <param name="httpContext">The current HTTP context containing the authenticated principal.</param>
    /// <param name="cancellationToken">The cancellation token for the request.</param>
    /// <returns>A successful HTTP response containing the next question or final user profile form element.</returns>
    private static async Task<IResult> PostMyInterviewAnswerAsync(
        AnswerDto answer,
        InterviewGateway.InterviewGatewayClient client,
        CurrentUserService currentUserService,
        IMapper mapper,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var user = await currentUserService.GetOrCreateAsync(httpContext.User, cancellationToken);
        if (user.CurrentInterviewId is null)
        {
            return Results.BadRequest(new ErrorDto("Interview has not been created yet. Load /my-interview first."));
        }

        try
        {
            var reply = await client.AnswerAsync(
                new AnswerRequest
                {
                    Id = user.CurrentInterviewId.Value.ToString("D"),
                    Answer = mapper.Map<Answer>(answer),
                },
                cancellationToken: cancellationToken);
            return Results.Ok(mapper.Map<FormElementDto>(reply.FormElement));
        }
        catch (RpcException exception)
        {
            return GrpcErrors.ToResult(exception);
        }
    }

    /// <summary>
    /// Removes the service-owned interview id from an interview display before returning it to REST clients.
    /// </summary>
    /// <param name="interview">The mapped interview display that still contains the gRPC interview id.</param>
    /// <returns>An interview display DTO whose shape intentionally omits the interview id.</returns>
    private static MyInterviewDisplayDto HideInterviewId(InterviewDisplayDto interview)
    {
        return new MyInterviewDisplayDto
        {
            Setup = interview.Setup,
            RequiredAnswers = interview.RequiredAnswers,
            CompletedSteps = interview.CompletedSteps,
            CurrentQuestion = interview.CurrentQuestion,
            Conclusion = interview.Conclusion,
        };
    }
}

/// <summary>
/// Converts InterviewService gRPC failures into stable REST status codes and error bodies.
/// </summary>
internal static class GrpcErrors
{
    /// <summary>
    /// Maps a gRPC exception to the ApiGateway HTTP response contract.
    /// </summary>
    /// <param name="exception">The gRPC exception thrown by the InterviewService client.</param>
    /// <returns>An HTTP result with the configured status code and an error DTO where applicable.</returns>
    public static IResult ToResult(RpcException exception)
    {
        var error = new ErrorDto(exception.Status.Detail);

        return exception.StatusCode switch
        {
            StatusCode.InvalidArgument => Results.BadRequest(error),
            StatusCode.NotFound => Results.NotFound(error),
            StatusCode.Cancelled => Results.StatusCode(499),
            _ => Results.Json(error, statusCode: StatusCodes.Status502BadGateway),
        };
    }
}
