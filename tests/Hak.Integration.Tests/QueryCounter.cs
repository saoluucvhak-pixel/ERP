using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Hak.Integration.Tests;

/// <summary>Đếm số câu lệnh đọc gửi tới CSDL (SQLite và PostgreSQL) để phát hiện truy vấn lặp theo từng dòng.</summary>
public sealed class QueryCounter : DbCommandInterceptor
{
    public int Count;
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    { Interlocked.Increment(ref Count); return result; }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    { Interlocked.Increment(ref Count); return ValueTask.FromResult(result); }
}
