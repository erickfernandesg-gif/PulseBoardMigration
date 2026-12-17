-- O banco soma os custos históricos. O C# decide o limiar, a mensagem e a faixa de deduplicação.
create or replace function public.read_budget_alert_candidates(p_after uuid, p_limit integer)
returns table("boardId" uuid, name text, "ownerId" uuid, budget numeric, spent text,
  "warningPercent" integer, "ownerActive" boolean, "inApp" boolean, "budgetAlerts" boolean)
language sql stable security invoker set search_path='' as $$
  with projects as materialized (
    select b.id,b.name,b.owner_id,b.budget_amount,b.budget_warning_percent
    from public.boards b
    where b.status<>'archived' and b.budget_amount>0 and (p_after is null or b.id>p_after)
    order by b.id limit least(greatest(coalesce(p_limit,200),1),200)
  )
  select b.id,b.name,b.owner_id,b.budget_amount,cost.spent::text,b.budget_warning_percent,
    coalesce(o.is_active,false),coalesce(p.in_app,true),coalesce(p.budget_alerts,true)
  from projects b
  left join public.profiles o on o.id=b.owner_id
  left join public.notification_preferences p on p.user_id=b.owner_id
  cross join lateral (
    select coalesce(sum(l.cost_rate_snapshot*l.minutes/60.0),0) spent
    from public.tasks t join public.time_logs l on l.task_id=t.id where t.board_id=b.id
  ) cost
  order by b.id;
$$;

create or replace function public.apply_budget_alert_plans(p_plans jsonb)
returns integer language sql security invoker set search_path='' as $$
  with eligible as materialized (
    select b.id as board_id,b.owner_id,plan.message,plan.deduplication_key
    from jsonb_to_recordset(p_plans) as plan(
      board_id uuid,recipient_id uuid,expected_name text,expected_budget numeric,expected_spent numeric,
      expected_warning integer,message text,deduplication_key text)
    join public.boards b on b.id=plan.board_id and b.owner_id=plan.recipient_id
    join public.profiles o on o.id=b.owner_id and o.is_active
    left join public.notification_preferences p on p.user_id=b.owner_id
    cross join lateral (
      select coalesce(sum(l.cost_rate_snapshot*l.minutes/60.0),0) spent
      from public.tasks t join public.time_logs l on l.task_id=t.id where t.board_id=b.id
    ) cost
    where b.status<>'archived' and b.budget_amount=plan.expected_budget and b.name=plan.expected_name
      and b.budget_warning_percent=plan.expected_warning
      and cost.spent=plan.expected_spent
      and coalesce(p.in_app,true) and coalesce(p.budget_alerts,true)
      and plan.deduplication_key is not null
    order by b.id
    for share of b
  ), inserted as (
    insert into public.notifications(recipient_id,user_id,board_id,type,title,message,action_url,priority,deduplication_key)
    select owner_id,owner_id,board_id,'budget_threshold','Alerta de orçamento',message,'/Executive','critical',deduplication_key
    from eligible order by board_id
    on conflict do nothing
    returning 1
  )
  select count(*)::integer from inserted;
$$;

revoke all on function public.read_budget_alert_candidates(uuid,integer),public.apply_budget_alert_plans(jsonb)
  from public,anon,authenticated;
grant execute on function public.read_budget_alert_candidates(uuid,integer),public.apply_budget_alert_plans(jsonb)
  to service_role;
