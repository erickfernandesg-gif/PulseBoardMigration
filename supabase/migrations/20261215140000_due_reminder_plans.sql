-- O aplicativo decide o tipo, destinatário e chave diária. O banco revalida e grava um lote atomicamente.
create or replace function public.read_due_reminder_candidates(
  p_before timestamptz, p_recipient uuid, p_after uuid, p_limit integer)
returns table (
  task_id uuid, row_version bigint, due_at timestamptz,
  assignee_id uuid, assignee_active boolean, assignee_in_app boolean, assignee_due_reminders boolean,
  owner_id uuid, owner_active boolean, owner_in_app boolean, owner_due_reminders boolean)
language sql stable security invoker set search_path='' as $$
  select t.id, t.row_version, t.due_date,
    t.assigned_to, coalesce(a.is_active,false), coalesce(ap.in_app,true), coalesce(ap.due_reminders,true),
    t.accountable_owner_id, coalesce(o.is_active,false), coalesce(op.in_app,true), coalesce(op.due_reminders,true)
  from public.tasks t
  join public.boards b on b.id=t.board_id
  left join public.profiles a on a.id=t.assigned_to
  left join public.profiles o on o.id=t.accountable_owner_id
  left join public.notification_preferences ap on ap.user_id=a.id
  left join public.notification_preferences op on op.user_id=o.id
  where t.archived_at is null and t.status<>'done' and b.status<>'archived'
    and t.due_date<p_before
    and (p_recipient is null or p_recipient in (t.assigned_to,t.accountable_owner_id))
    and (p_after is null or t.id>p_after)
  order by t.id
  limit least(greatest(coalesce(p_limit,200),1),200);
$$;

create or replace function public.apply_due_reminder_plans(p_plans jsonb)
returns integer language sql security invoker set search_path='' as $$
  with eligible as materialized (
    select t.id as task_id, t.board_id, t.title as task_title,
      plan.recipient_id, plan.type, plan.title, plan.priority, plan.deduplication_key
    from jsonb_to_recordset(p_plans) as plan(
      task_id uuid, row_version bigint, due_at timestamptz, recipient_id uuid,
      type text, title text, priority text, deduplication_key text)
    join public.tasks t on t.id=plan.task_id and t.row_version=plan.row_version
    join public.boards b on b.id=t.board_id
    join public.profiles person on person.id=plan.recipient_id and person.is_active
    left join public.notification_preferences pref on pref.user_id=person.id
    where t.due_date=plan.due_at and t.archived_at is null and t.status<>'done' and b.status<>'archived'
      and plan.recipient_id in (t.assigned_to,t.accountable_owner_id)
      and coalesce(pref.in_app,true) and coalesce(pref.due_reminders,true)
      and plan.type in ('task_due_soon','task_overdue')
      and plan.deduplication_key is not null
    order by t.id, plan.recipient_id
    for share of t
  ), inserted as (
    insert into public.notifications(recipient_id,user_id,task_id,board_id,type,title,message,action_url,priority,deduplication_key)
    select recipient_id,recipient_id,task_id,board_id,type,title,task_title,
      '/Boards/Details/'||board_id,priority,deduplication_key
    from eligible
    order by task_id, recipient_id, deduplication_key
    on conflict do nothing
    returning 1
  )
  select count(*)::integer from inserted;
$$;

revoke all on function public.read_due_reminder_candidates(timestamptz,uuid,uuid,integer),
  public.apply_due_reminder_plans(jsonb) from public,anon,authenticated;
grant execute on function public.read_due_reminder_candidates(timestamptz,uuid,uuid,integer),
  public.apply_due_reminder_plans(jsonb) to service_role;
