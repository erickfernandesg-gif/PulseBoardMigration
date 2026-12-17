-- A lógica e o agendamento migraram para C# e GitHub Actions.
-- A rotina antiga permanece no esquema apenas para uma eventual reversão.
do $$ declare task_job bigint; begin
 select jobid into task_job from cron.job where jobname='pulseboard-sla-alerts';
 if task_job is not null then perform cron.alter_job(task_job, active := false); end if;
end $$;
