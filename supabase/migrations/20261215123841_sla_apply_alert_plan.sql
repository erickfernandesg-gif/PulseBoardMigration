-- Aplicação atômica de um plano decidido pelo executor C#.
-- Depende da coluna sla_revision da migração de SLA.
create or replace function public.apply_sla_alert_plan(
 p_task_id uuid, p_expected_version bigint, p_expected_revision bigint,
 p_expected_due timestamptz, p_recipient uuid, p_level text, p_dedup text)
returns boolean language plpgsql security definer set search_path='' as $$
declare task public.tasks%rowtype; affected integer;
begin
 if p_level not in ('warning','breached','escalated') or p_recipient is null
    or p_dedup is null or length(p_dedup)>200 then
   raise exception 'Plano de alerta inválido';
 end if;
 select * into task from public.tasks where id=p_task_id for update;
 if not found or task.archived_at is not null or task.status='done'
    or task.row_version is distinct from p_expected_version
    or task.sla_revision is distinct from p_expected_revision
    or task.sla_due_at is distinct from p_expected_due then return false; end if;
 insert into public.notifications(recipient_id,user_id,task_id,board_id,type,title,message,action_url,priority,deduplication_key)
 values(p_recipient,p_recipient,task.id,task.board_id,'sla_'||p_level,
   case p_level when 'warning' then 'SLA próximo do limite' when 'breached' then 'SLA violado' else 'SLA escalonado' end,
   task.title,'/Boards/Details/'||task.board_id,case when p_level='warning' then 'normal' else 'high' end,p_dedup)
 on conflict(deduplication_key) where deduplication_key is not null do nothing;
 get diagnostics affected = row_count;
 if task.sla_level is distinct from p_level then update public.tasks set sla_level=p_level where id=task.id; end if;
 return affected=1;
end $$;
revoke all on function public.apply_sla_alert_plan(uuid,bigint,bigint,timestamptz,uuid,text,text) from public,anon,authenticated;
grant execute on function public.apply_sla_alert_plan(uuid,bigint,bigint,timestamptz,uuid,text,text) to service_role;
