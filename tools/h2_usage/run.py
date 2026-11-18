"""Run or resume the R14 archive publication, recording recoverable worker failures."""
import psycopg

from catalog import source_metadata
from publish import identity, main


def record_failure():
    with psycopg.connect() as conn:
        _,lineage,_ = source_metadata(conn)
        run = identity(lineage)
        owns_lock = conn.execute("SELECT pg_try_advisory_xact_lock(hashtextextended(%s,0))",(str(run),)).fetchone()[0]
        if owns_lock:
            conn.execute("""UPDATE ml.h2_usage_runs SET status='failed',updated_at=now()
                            WHERE id=%s AND status='running'""",(run,))


if __name__ == "__main__":
    try:
        main()
    except (KeyboardInterrupt,Exception):
        record_failure()
        raise
