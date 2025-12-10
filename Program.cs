using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

var builder = WebApplication.CreateBuilder(args);

// Dependency injection registrations
builder.Services.AddSingleton<IGreetingService, GreetingService>();
builder.Services.AddScoped<ITimeService, TimeService>();
builder.Services.AddAuthorization();

var app = builder.Build();

// Shared state for synchronization demos
var syncCounter = 0;
var lockGate = new object();
var monitorGate = new object();
var semaphore = new SemaphoreSlim(initialCount: 2, maxCount: 2);

// Default middleware examples
app.UseHttpsRedirection();

// Serve static files from wwwroot and set index.html as default
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthorization();

// Custom middleware (inline) for correlation ID and timing
app.Use(async (context, next) =>
{
    var correlationId = context.Request.Headers["X-Correlation-ID"].FirstOrDefault()
                        ?? Guid.NewGuid().ToString();
    context.Response.Headers["X-Correlation-ID"] = correlationId;

    var sw = Stopwatch.StartNew();
    await next();
    sw.Stop();

    app.Logger.LogInformation("Request {Path} took {Elapsed} ms (CorrelationId: {CorrelationId})",
        context.Request.Path, sw.ElapsedMilliseconds, correlationId);
});

// Custom middleware class adding a header
app.UseMiddleware<CustomHeaderMiddleware>();

// Endpoints that receive dependencies from DI
app.MapGet("/hello/{name}", (string name, IGreetingService greeter) =>
    Results.Ok(new { Message = greeter.Greet(name) }));

app.MapGet("/time", (ITimeService clock) =>
    Results.Ok(new { Utc = clock.UtcNow, Local = clock.Now }));

// API endpoint to serve a list of users for the AJAX demo
app.MapGet("/api/users", () =>
{
    var users = new[]
    {
        new { Id = 1, Name = "Ada Lovelace" },
        new { Id = 2, Name = "Grace Hopper" },
        new { Id = 3, Name = "Charles Babbage" }
    };
    return Results.Ok(users);
});

// Synchronization primitive demos
app.MapPost("/sync/lock", () =>
{
    int before;
    int after;
    lock (lockGate)
    {
        before = syncCounter;
        Thread.Sleep(30);
        syncCounter++;
        after = syncCounter;
    }

    return Results.Json(new { primitive = "lock", before, after, message = "Mutual exclusion via lock (Monitor.Enter)" });
});

app.MapPost("/sync/monitor", () =>
{
    if (!Monitor.TryEnter(monitorGate, TimeSpan.FromMilliseconds(50)))
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    try
    {
        syncCounter++;
        return Results.Json(new
        {
            primitive = "Monitor.TryEnter/Exit",
            value = syncCounter,
            note = "Explicit enter/exit with timeout to avoid deadlocks"
        });
    }
    finally
    {
        Monitor.Exit(monitorGate);
    }
});

app.MapPost("/sync/semaphore", async () =>
{
    if (!await semaphore.WaitAsync(TimeSpan.FromMilliseconds(200)))
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    try
    {
        var inFlight = semaphore.CurrentCount;
        var value = Interlocked.Increment(ref syncCounter);
        await Task.Delay(50);

        return Results.Json(new
        {
            primitive = "SemaphoreSlim",
            value,
            availableSlots = inFlight,
            note = "Limits concurrent callers; starts with 2 slots"
        });
    }
    finally
    {
        semaphore.Release();
    }
});

// Example showing how to avoid SQL injection with parameters (illustrative, not executing SQL)
app.MapGet("/safe-sql-demo", () =>
{
    string userSuppliedName = "O'Reilly"; // contains a quote that would break concatenated SQL
    string parameterizedSql = "SELECT * FROM Users WHERE Name = @name";
    var parameters = new Dictionary<string, object?> { ["@name"] = userSuppliedName };

    return Results.Json(new { parameterizedSql, parameters });
});

// Simulated execution showing the same parameterized command safely filtering data
app.MapGet("/safe-sql-demo/run", () =>
{
    string userSuppliedName = "O'Reilly";
    string parameterizedSql = "SELECT Id, Name FROM Users WHERE Name = @name";
    var parameters = new Dictionary<string, object?> { ["@name"] = userSuppliedName };

    var fakeDatabase = new[]
    {
        new { Id = 1, Name = "Ada" },
        new { Id = 2, Name = "O'Reilly" },
        new { Id = 3, Name = "Grace" }
    };

    var results = fakeDatabase
        .Where(row => string.Equals(row.Name, userSuppliedName, StringComparison.OrdinalIgnoreCase))
        .ToList();

    return Results.Json(new { parameterizedSql, parameters, results, note = "Simulated execution using parameters; avoid string concatenation." });
});

app.MapGet("/", () => Results.Redirect("/index.html"));

// Endpoint to run all the C# feature demonstrations and print to the console
app.MapGet("/run-demos", () =>
{
    // == vs Equals
    Person a = new("Ada", 42);
    Person b = new("Ada", 42);
    Person c = a;

    Console.WriteLine("Comparing two different instances with the same data:");
    Console.WriteLine($"a == b       -> {a == b}    (reference equality operator)");
    Console.WriteLine($"a.Equals(b)  -> {a.Equals(b)}    (Object.Equals falls back to reference when not overridden)");

    Console.WriteLine("\nComparing two references to the same instance:");
    Console.WriteLine($"a == c       -> {a == c}");
    Console.WriteLine($"a.Equals(c)  -> {a.Equals(c)}");

    Console.WriteLine("\nOverriding Equals (and typically GetHashCode) makes value comparison possible.");

    // ref and out
    Console.WriteLine("\nUsing ref to let a method modify the caller's variable:");
    int score = 10;
    Console.WriteLine($"Initial score: {score}");
    BoostScore(ref score);
    Console.WriteLine($"After BoostScore(ref score): {score}");

    Console.WriteLine("\nUsing out to return an extra value and enforce assignment in the callee:");
    bool parsed = TryParseAge("35", out int age1);
    Console.WriteLine($"TryParseAge(\"35\", out age1)  -> success: {parsed}, age1: {age1}");
    parsed = TryParseAge("oops", out int age2);
    Console.WriteLine($"TryParseAge(\"oops\", out age2) -> success: {parsed}, age2: {age2}");

    // Find vs FirstOrDefault
    Console.WriteLine("\nComparing List<T>.Find() vs LINQ FirstOrDefault():");
    var numbers = new[] { 1, 3, 5, 7, 9 }.ToList();
    int firstOddAboveFiveWithFind = numbers.Find(n => n > 5);                     // specific to List<T>
    int firstOddAboveFiveWithFirstOrDefault = numbers.FirstOrDefault(n => n > 5); // works on any IEnumerable<T>
    Console.WriteLine($"Find(n > 5)           -> {firstOddAboveFiveWithFind}");
    Console.WriteLine($"FirstOrDefault(n > 5) -> {firstOddAboveFiveWithFirstOrDefault}");

    int notFoundWithFind = numbers.Find(n => n < 0);
    int notFoundWithFirstOrDefault = numbers.FirstOrDefault(n => n < 0);
    Console.WriteLine($"Find(n < 0) returns default(T): {notFoundWithFind} (0 for int)");
    Console.WriteLine($"FirstOrDefault(n < 0) also returns default(T): {notFoundWithFirstOrDefault} (0 for int)");

    // Dependency injection
    Console.WriteLine("\nDependency injection with constructor injection:");
    INotifier notifier = new Notifier(new ConsoleEmailSender());
    notifier.Notify("Ada", "Injected sender used in production.");

    INotifier testNotifier = new Notifier(new FakeEmailSender());
    testNotifier.Notify("TestUser", "Injected fake sender used for testing.");

    Console.WriteLine("\nInterface vs abstract vs concrete classes:");
    ILogger logger = new ConsoleLogger(); // interface + concrete implementation
    logger.Log("Logging via interface and concrete class.");

    ReportGenerator generator = new PdfReportGenerator(logger); // abstract base + concrete derived
    generator.Generate("Quarterly report content");

    // Class vs struct
    Console.WriteLine("\nClass vs struct (reference type vs value type copy behavior):");
    var classPoint1 = new PointClass(1, 1);
    var classPoint2 = classPoint1; // copies reference
    classPoint2.X = 99;
    Console.WriteLine($"PointClass -> original X: {classPoint1.X}, copied X: {classPoint2.X} (both changed)");

    var structPoint1 = new PointStruct(1, 1);
    var structPoint2 = structPoint1; // copies value
    structPoint2.X = 99;
    Console.WriteLine($"PointStruct -> original X: {structPoint1.X}, copied X: {structPoint2.X} (original unchanged)");

    // Enum
    Console.WriteLine("\nEnum demo:");
    Day today = Day.Wednesday;
    Console.WriteLine($"Today: {today} (int value {(int)today})");
    Day weekend = Day.Saturday | Day.Sunday;
    Console.WriteLine($"Weekend flags: {weekend} (combined bits {(int)weekend})");
    Console.WriteLine($"Has Saturday? {weekend.HasFlag(Day.Saturday)}");
    Console.WriteLine($"Has Friday?   {weekend.HasFlag(Day.Friday)}");

    // Garbage collection
    Console.WriteLine("\nGarbage collection demo (allocate, drop references, and force a collection):");
    CreateAndForgetObjects();
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    Console.WriteLine("Forced GC run; unreachable objects with finalizers would have been cleaned up.");

    // Value type (struct) vs enum (value type) vs simple class (reference type)
    Console.WriteLine("\nStruct, enum, and class examples:");
    Location loc1 = new(10, 20);
    Location loc2 = loc1; // value copy
    loc2.X = 999;
    Console.WriteLine($"Location struct copy -> original X: {loc1.X}, copied X: {loc2.X} (value type stays independent)");

    Importance importance = Importance.High;
    Console.WriteLine($"Importance enum value: {importance} ({(int)importance})");

    Car car1 = new("RoadRunner");
    Car car2 = car1; // reference copy
    car2.Model = "DesertFox";
    Console.WriteLine($"Car class copy -> original model: {car1.Model}, copied model: {car2.Model} (reference types share instance)");

    // Virtual and Abstract method overriding
    Console.WriteLine("\nVirtual vs. Abstract for method overriding:");

    // Virtual example: Base class provides a default implementation that can be optionally overridden.
    Animal genericAnimal = new();
    Animal dog = new Dog(); // Polymorphism: treating a Dog as an Animal
    Console.WriteLine($"genericAnimal.Speak() -> {genericAnimal.Speak()} (base implementation)");
    Console.WriteLine($"dog.Speak()           -> {dog.Speak()} (overridden implementation)");

    // Abstract example: Base class defines a contract that MUST be implemented by derived classes.
    List<Shape> shapes =
    [
        new Circle(5),
        new Square(4)
    ];
    Console.WriteLine("\nPolymorphism with an abstract base class:");
    foreach (var shape in shapes)
    {
        // The correct GetArea() is called based on the object's actual type.
        Console.WriteLine($"{shape.GetType().Name} area: {shape.GetArea():F2}");
    }

    return Results.Content("C# demos executed. Check the console output.", "text/plain");
});

app.Run();

// Local helpers (must appear before type declarations to keep top-level statements valid)
static void BoostScore(ref int value) => value += 5;

static bool TryParseAge(string text, out int age) => int.TryParse(text, out age);

static void CreateAndForgetObjects()
{
    for (int i = 0; i < 3; i++)
    {
        _ = new DemoResource(i);
    }
    // All DemoResource instances become unreachable after this method exits.
}

// Services
public interface IGreetingService
{
    string Greet(string name);
}

public sealed class GreetingService : IGreetingService
{
    public string Greet(string name) => $"Hello, {name}! (from DI singleton)";
}

public interface ITimeService
{
    DateTime UtcNow { get; }
    DateTime Now { get; }
}

public sealed class TimeService : ITimeService
{
    public DateTime UtcNow => DateTime.UtcNow;
    public DateTime Now => DateTime.Now;
}

// Custom middleware class
file sealed class CustomHeaderMiddleware
{
    private readonly RequestDelegate _next;

    public CustomHeaderMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.TryAdd("X-App-Name", "CSharpInterviewPrep");
            return Task.CompletedTask;
        });

        await _next(context);
    }
}

public sealed class Person(string name, int age)
{
    public string Name { get; } = name;
    public int Age { get; } = age;
}

public sealed class PointClass(int x, int y)
{
    public int X { get; set; } = x;
    public int Y { get; set; } = y;
}

public struct PointStruct
{
    public int X { get; set; }
    public int Y { get; set; }

    public PointStruct(int x, int y)
    {
        X = x;
        Y = y;
    }
}

public struct Location
{
    public int X { get; set; }
    public int Y { get; set; }

    public Location(int x, int y)
    {
        X = x;
        Y = y;
    }
}

public sealed class DemoResource(int id)
{
    ~DemoResource()
    {
        Console.WriteLine($"DemoResource {id} finalized.");
    }
}

[Flags]
public enum Day
{
    None = 0,
    Monday = 1 << 0,
    Tuesday = 1 << 1,
    Wednesday = 1 << 2,
    Thursday = 1 << 3,
    Friday = 1 << 4,
    Saturday = 1 << 5,
    Sunday = 1 << 6
}

public enum Importance
{
    Low = 0,
    Medium = 1,
    High = 2
}

public interface INotifier
{
    void Notify(string recipient, string message);
}

public sealed class Notifier(IEmailSender emailSender) : INotifier
{
    public void Notify(string recipient, string message) =>
        emailSender.Send(recipient, message);
}

public interface IEmailSender
{
    void Send(string recipient, string body);
}

public sealed class ConsoleEmailSender : IEmailSender
{
    public void Send(string recipient, string body) =>
        Console.WriteLine($"[ConsoleEmailSender] To: {recipient}, Body: {body}");
}

public sealed class FakeEmailSender : IEmailSender
{
    public void Send(string recipient, string body) =>
        Console.WriteLine($"[FakeEmailSender] Captured message -> To: {recipient}, Body: {body}");
}

public interface ILogger
{
    void Log(string message);
}

public sealed class ConsoleLogger : ILogger
{
    public void Log(string message) =>
        Console.WriteLine($"[ConsoleLogger] {message}");
}

public abstract class ReportGenerator
{
    private readonly ILogger _logger;

    protected ReportGenerator(ILogger logger) => _logger = logger;

    public void Generate(string content)
    {
        _logger.Log("Starting report generation...");
        GenerateCore(content);
        _logger.Log("Finished report generation.");
    }

    protected abstract void GenerateCore(string content);
}

public sealed class PdfReportGenerator : ReportGenerator
{
    public PdfReportGenerator(ILogger logger) : base(logger) { }

    protected override void GenerateCore(string content) =>
        Console.WriteLine($"[PdfReportGenerator] Rendering PDF with content: {content}");
}

public sealed class Car
{
    public string Model { get; set; }

    public Car(string model)
    {
        Model = model;
    }
}

// Classes for virtual/override demo
public class Animal
{
    // A virtual method provides a default implementation and can be overridden by derived classes.
    public virtual string Speak() => "Generic animal sound";
}

public sealed class Dog : Animal
{
    // The override keyword replaces the base class's virtual implementation.
    public override string Speak() => "Woof!";
}

// Classes for abstract/override demo
public abstract class Shape
{
    // An abstract method provides no implementation.
    // It defines a contract that derived classes MUST implement.
    public abstract double GetArea();
}

public sealed class Circle : Shape
{
    private readonly double _radius;

    public Circle(double radius) => _radius = radius;

    // The override keyword provides the required implementation for the abstract method.
    public override double GetArea() => Math.PI * _radius * _radius;
}

public sealed class Square : Shape
{
    private readonly double _side;
    public Square(double side) => _side = side;

    public override double GetArea() => _side * _side;
}

// Expose the auto-generated Program class for WebApplicationFactory
public partial class Program { }
