using System.Diagnostics;
using Npgsql;

namespace NbaBetMotor.Api.Services;

public sealed class H2ComparisonWorker(NpgsqlDataSource source, IConfiguration configuration,
    IWebHostEnvironment environment, ILogger<H2ComparisonWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var cmd=source.CreateCommand("""
                    SELECT r.id FROM ml.h2_comparison_runs r WHERE r.status IN ('queued','running')
                    AND NOT EXISTS (SELECT 1 FROM pg_locks l WHERE l.locktype='advisory' AND l.granted
                        AND l.database=(SELECT oid FROM pg_database WHERE datname=current_database()) AND l.objsubid=1
                        AND l.classid=(hashtextextended(r.id::text,0)>>32 & 4294967295)::oid
                        AND l.objid=(hashtextextended(r.id::text,0) & 4294967295)::oid)
                    ORDER BY r.created_at LIMIT 1
                    """);
                if (await cmd.ExecuteScalarAsync(ct) is Guid id) await ExecuteRun(id,ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogError(error,"Model karşılaştırma kuyruğu okunamadı."); }
            await Task.Delay(TimeSpan.FromSeconds(5),ct);
        }
    }

    private async Task ExecuteRun(Guid id,CancellationToken ct)
    {
        // A second API instance should not launch another Python supervisor for this queue.
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var claim=new NpgsqlCommand("SELECT pg_try_advisory_lock(186872682,19)",conn);
        if (await claim.ExecuteScalarAsync(ct) is not true) return;
        try
        {
            var configured=configuration["H2Comparison:WorkerDirectory"];
            var dir=configured ?? FindDirectory(environment.ContentRootPath);
            if(dir==null || !File.Exists(Path.Combine(dir,"worker.py"))) throw new FileNotFoundException();
            var executable=configuration["H2Comparison:Python"] ?? Path.Combine(dir,".venv",OperatingSystem.IsWindows()?"Scripts/python.exe":"bin/python");
            var start=new ProcessStartInfo(executable) { WorkingDirectory=dir, UseShellExecute=false };
            start.ArgumentList.Add("worker.py");
            start.ArgumentList.Add("--run-id");
            start.ArgumentList.Add(id.ToString());
            var db=new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("NbaBetMotor"));
            start.Environment["PGHOST"]=db.Host;
            start.Environment["PGPORT"]=db.Port.ToString();
            start.Environment["PGDATABASE"]=db.Database;
            if(!string.IsNullOrEmpty(db.Username)) start.Environment["PGUSER"]=db.Username;
            if(!string.IsNullOrEmpty(db.Password)) start.Environment["PGPASSWORD"]=db.Password;
            using var process=Process.Start(start) ?? throw new InvalidOperationException();
            try { await process.WaitForExitAsync(ct); }
            catch (OperationCanceledException) when(ct.IsCancellationRequested)
            {
                if (!process.HasExited) process.Kill(entireProcessTree:true);
                throw;
            }
            if(process.ExitCode!=0) throw new InvalidOperationException($"Worker exit code {process.ExitCode}");
        }
        catch(Exception e) when(!ct.IsCancellationRequested)
        {
            logger.LogError(e,"Karşılaştırma çalıştırıcısı başlatılamadı veya durdu. {Run}",id);
            await using var fail=new NpgsqlCommand("""
                UPDATE ml.h2_comparison_runs SET status='failed', completed_at=now(),
                    error='Model çalıştırıcısı durdu. Python ortamını ve API günlüğünü kontrol edip çalışmayı sürdürün.'
                WHERE id=@id AND status IN ('running','queued')
                """,conn);
            fail.Parameters.AddWithValue("id",id);
            await fail.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            await using var unlock=new NpgsqlCommand("SELECT pg_advisory_unlock(186872682,19)",conn);
            await unlock.ExecuteScalarAsync(CancellationToken.None);
        }
    }

    private static string? FindDirectory(string root)
    {
        for(var parent=new DirectoryInfo(root); parent!=null; parent=parent.Parent)
        {
            var path=Path.Combine(parent.FullName,"tools","h2_comparison");
            if(File.Exists(Path.Combine(path,"worker.py"))) return path;
        }
        return null;
    }
}
