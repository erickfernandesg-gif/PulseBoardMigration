-- Confirma que o executor tem o papel correto antes de ler candidatos.
create or replace function public.sla_worker_probe()
returns boolean language sql security invoker set search_path='' as $$ select true $$;
revoke all on function public.sla_worker_probe() from public,anon,authenticated;
grant execute on function public.sla_worker_probe() to service_role;
