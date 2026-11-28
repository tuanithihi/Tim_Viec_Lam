using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using System.Data.Common;
using TimViecLam.Areas.Admin.Data;

namespace TimViecLam.Tests;

/// <summary>
/// Lớp trợ giúp dùng chung cho tất cả test giai đoạn.
/// Cung cấp WebApplicationFactory với DB InMemory.
/// </summary>
public class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = "TimViecLamTest_" + Guid.NewGuid().ToString("N");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Test");

        builder.ConfigureServices(services =>
        {
            // Thay thế DataContext bằng InMemory với tên cố định cho phiên chạy test này
            var descriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(DbContextOptions<DataContext>));
            if (descriptor != null) services.Remove(descriptor);

            services.AddDbContext<DataContext>(options =>
                options.UseInMemoryDatabase(_dbName));
        });
    }
}

/// <summary>
/// Interceptor đếm số câu lệnh SQL thực thi trên EF Core dùng cho kiểm thử N+1.
/// </summary>
public sealed class QueryCounterInterceptor : DbCommandInterceptor
{
    private int _queryCount;
    private readonly List<string> _commands = new();

    public int QueryCount => _queryCount;
    public IReadOnlyList<string> Commands => _commands;

    public void Reset()
    {
        Interlocked.Exchange(ref _queryCount, 0);
        lock (_commands)
        {
            _commands.Clear();
        }
    }

    private void Record(DbCommand command)
    {
        Interlocked.Increment(ref _queryCount);
        lock (_commands)
        {
            _commands.Add(command.CommandText);
        }
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        Record(command);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Record(command);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result)
    {
        Record(command);
        return base.ScalarExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        Record(command);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }
}

/// <summary>
/// Đại diện môi trường SQLite in-memory tự động giải phóng tài nguyên.
/// </summary>
public sealed class SqliteTestDb : IDisposable
{
    public DataContext Context { get; }
    public SqliteConnection Connection { get; }
    public QueryCounterInterceptor QueryCounter { get; }

    public SqliteTestDb(DataContext context, SqliteConnection connection, QueryCounterInterceptor queryCounter)
    {
        Context = context;
        Connection = connection;
        QueryCounter = queryCounter;
    }

    public void Dispose()
    {
        Context.Dispose();
        Connection.Dispose();
    }
}

/// <summary>
/// Phương thức trợ giúp tạo DbContext độc lập cho unit test (hỗ trợ InMemory và SQLite).
/// </summary>
public static class TestDbHelper
{
    /// <summary>Tạo DataContext với InMemory database tên duy nhất.</summary>
    public static DataContext CreateInMemoryContext()
    {
        var options = new DbContextOptionsBuilder<DataContext>()
            .UseInMemoryDatabase(databaseName: "TimViecLamTest_" + Guid.NewGuid())
            .Options;
        return new DataContext(options);
    }

    /// <summary>Tạo DataContext với SQLite In-Memory database thực sự (hỗ trợ unique/foreign key constraints và đếm query).</summary>
    public static SqliteTestDb CreateSqliteContext()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();

        var counter = new QueryCounterInterceptor();
        var options = new DbContextOptionsBuilder<DataContext>()
            .UseSqlite(connection)
            .AddInterceptors(counter)
            .Options;

        var context = new DataContext(options);
        context.Database.EnsureCreated();
        counter.Reset();
        return new SqliteTestDb(context, connection, counter);
    }
}
