using Microsoft.AspNetCore.Http.Features;
using NaeTime.Hardware.FPVGate.Simulator;
using System.Text.Json;
using System.Text.Json.Nodes;

// A pretend FPVGate for testing without the hardware. It serves the RotorHazard interface of FPVGate firmware 1.9.0 on, which is
// all NaeTime uses: GET /api/rh/info, GET /api/rh/clock, POST /api/rh/node and the GET /api/rh/events stream.
WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<GateOptions>(builder.Configuration.GetSection("Gate"));
builder.Services.AddSingleton<SimulatedGate>();
builder.Services.AddHostedService(services => services.GetRequiredService<SimulatedGate>());

WebApplication app = builder.Build();

app.MapGet("/", (SimulatedGate gate) => Results.Text(gate.Describe()));

app.MapGet("/api/rh/info", (SimulatedGate gate) => Json(gate.GetInfo()));

app.MapGet("/api/rh/clock", (SimulatedGate gate) => Json(new JsonObject { ["us"] = gate.ReadClock() }));

app.MapPost("/api/rh/node", async (HttpRequest request, SimulatedGate gate) =>
{
    // The gate's JSON handler only takes a body sent as exactly "application/json" (no charset); anything else falls through to 404
    if (!string.Equals(request.ContentType, "application/json", StringComparison.OrdinalIgnoreCase))
    {
        return Results.Text($"File Not Found\n\nURI: {request.Path}\nMethod: POST\n", statusCode: StatusCodes.Status404NotFound);
    }

    JsonObject? body;
    try
    {
        body = await JsonSerializer.DeserializeAsync<JsonObject>(request.Body, cancellationToken: request.HttpContext.RequestAborted);
    }
    catch (JsonException)
    {
        return Json(new JsonObject { ["error"] = "bad json" }, StatusCodes.Status400BadRequest);
    }

    JsonObject? stored = gate.SetNode(GetInt(body, "node") ?? -1, GetInt(body, "frequency"), GetInt(body, "enter"), GetInt(body, "exit"));
    return stored is null
        ? Json(new JsonObject { ["error"] = "no such node" }, StatusCodes.Status400BadRequest)
        : Json(stored);
});

app.MapGet("/api/rh/events", async (HttpContext context, SimulatedGate gate) =>
{
    // Only sent to a client that says it accepts an event stream; a browser's address bar gets 404
    if (!context.Request.Headers.Accept.ToString().Contains("text/event-stream", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsync("File Not Found");
        return;
    }

    context.Response.ContentType = "text/event-stream";
    context.Response.Headers.CacheControl = "no-cache";
    context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

    CancellationToken token = context.RequestAborted;
    using SimulatedGate.Subscription subscription = gate.Subscribe();
    try
    {
        await context.Response.WriteAsync("retry: 1000\r\n\r\n", token);
        await context.Response.Body.FlushAsync(token);

        await foreach (string message in subscription.Reader.ReadAllAsync(token))
        {
            await context.Response.WriteAsync(message, token);
            await context.Response.Body.FlushAsync(token);
        }
    }
    catch (OperationCanceledException)
    {
        // The client went
    }
});

// Not part of the gate: has the node's pilot fly through now, rather than waiting for their next lap
app.MapPost("/sim/flyby", (SimulatedGate gate, int node = 0) =>
    gate.TriggerFlyBy(node) is long peakUs
        ? Json(new JsonObject { ["status"] = "OK", ["node"] = node, ["peakUs"] = peakUs })
        : Json(new JsonObject { ["error"] = "no such node" }, StatusCodes.Status400BadRequest));

app.Run();

static IResult Json(JsonObject json, int statusCode = StatusCodes.Status200OK)
    => Results.Text(json.ToJsonString(), "application/json", statusCode: statusCode);

static int? GetInt(JsonObject? json, string name)
    => json?[name] is JsonValue value && value.TryGetValue(out int result) ? result : null;
