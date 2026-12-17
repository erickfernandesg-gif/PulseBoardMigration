-- A aplicação decide a ocorrência e o próximo vencimento. Versões do PostgreSQL protegem os dados lidos.
create or replace function public.read_recurring_task_candidates(p_now timestamptz, p_after_due timestamptz, p_after uuid, p_limit integer)
returns table(id uuid, "ruleVersion" text, "boardVersion" text, "nextRunAt" timestamptz, cadence text,
  "intervalCount" integer, "endsAt" timestamptz, "maxOccurrences" integer, "occurrencesCreated" integer,
  "timeZone" text, "dueAfterDays" integer, "targetStatus" text, columns text[])
language sql stable security invoker set search_path='' as $$
  select r.id,r.xmin::text,b.xmin::text,r.next_run_at,r.cadence,r.interval_count,r.ends_at,r.max_occurrences,
    r.occurrences_created,r.time_zone,r.due_after_days,r.target_status,
    array(select c.value->>'id'
      from jsonb_array_elements(coalesce(b.settings,'[]'::jsonb)) with ordinality c(value,position)
      where c.value->>'id' is not null order by c.position)
  from public.recurring_task_rules r join public.boards b on b.id=r.board_id
  where r.is_active and b.status<>'archived' and r.next_run_at<=p_now and (p_after is null or (r.next_run_at,r.id)>(p_after_due,p_after))
  order by r.next_run_at,r.id limit least(greatest(coalesce(p_limit,200),1),200);
$$;

create or replace function public.apply_recurring_task_plan(
  p_id uuid, p_rule_version text, p_board_version text, p_status text,
  p_scheduled_at timestamptz, p_next_run_at timestamptz, p_start_date date, p_due_date date,
  p_active_after_insert boolean, p_active_after_conflict boolean)
returns boolean language plpgsql security invoker set search_path='' as $$
declare r public.recurring_task_rules%rowtype; project public.boards%rowtype; inserted integer;
begin
  select rule.* into r from public.recurring_task_rules rule
  where rule.id=p_id and rule.is_active and rule.xmin::text=p_rule_version for update;
  if not found then return false; end if;

  select b.* into project from public.boards b
  where b.id=r.board_id and b.status<>'archived' and b.xmin::text=p_board_version for share;
  if not found then return false; end if;

  if p_status is null then
    update public.recurring_task_rules set is_active=false,updated_at=now() where id=r.id;
    return false;
  end if;

  if p_scheduled_at is null or p_next_run_at is null or p_next_run_at<=p_scheduled_at
    or p_scheduled_at<r.next_run_at or p_start_date is null or p_due_date is null
    or p_active_after_insert is null or p_active_after_conflict is null
    or not exists (select 1 from jsonb_array_elements(coalesce(project.settings,'[]'::jsonb)) col
      where col->>'id'=p_status) then
    raise exception 'Plano de recorrência inválido';
  end if;

  insert into public.tasks(id,board_id,title,description,status,priority,start_date,due_date,assigned_to,accountable_owner_id,
    created_by,workflow_state,estimated_minutes,custom_fields,recurring_rule_id,recurrence_scheduled_at,position_index,created_at,updated_at)
  values(gen_random_uuid(),r.board_id,r.title,r.description,p_status,r.priority,
    p_start_date::timestamp at time zone 'UTC',p_due_date::timestamp at time zone 'UTC',
    r.assigned_to,coalesce(r.assigned_to,r.created_by),r.created_by,
    case when r.assigned_to is null then 'waiting_external' else 'inbox' end,greatest(r.estimated_minutes,0),
    r.custom_fields,r.id,p_scheduled_at,
    (select coalesce(max(t.position_index),-1)+1 from public.tasks t
      where t.board_id=r.board_id and t.status=p_status and t.archived_at is null),now(),now())
  on conflict(recurring_rule_id,recurrence_scheduled_at) where recurring_rule_id is not null do nothing;
  get diagnostics inserted=row_count;

  update public.recurring_task_rules
    set next_run_at=p_next_run_at,
      last_run_at=case when inserted=1 then now() else last_run_at end,
      occurrences_created=occurrences_created+inserted,updated_at=now(),
      is_active=case when inserted=1 then p_active_after_insert else p_active_after_conflict end
    where id=r.id;
  return inserted=1;
end $$;

revoke all on function public.read_recurring_task_candidates(timestamptz,timestamptz,uuid,integer),
  public.apply_recurring_task_plan(uuid,text,text,text,timestamptz,timestamptz,date,date,boolean,boolean)
  from public,anon,authenticated;
grant execute on function public.read_recurring_task_candidates(timestamptz,timestamptz,uuid,integer),
  public.apply_recurring_task_plan(uuid,text,text,text,timestamptz,timestamptz,date,date,boolean,boolean) to service_role;
