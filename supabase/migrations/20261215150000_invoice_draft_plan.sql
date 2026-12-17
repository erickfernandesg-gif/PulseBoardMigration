-- O C# monta os itens do rascunho. A RPC revalida o conjunto e os valores sob bloqueio.
create or replace function public.read_invoice_draft_logs(
  p_client_id uuid,p_board_id uuid,p_period_start date,p_period_end date)
returns jsonb language plpgsql stable security definer set search_path='' as $$
declare result jsonb;
begin
  if (select auth.uid()) is null or not public.is_manager() or not private.can_edit_board(p_board_id) then
    raise exception 'Acesso financeiro negado.' using errcode='42501';
  end if;
  if not exists(select 1 from public.client_contracts c where c.client_id=p_client_id
    and c.board_id=p_board_id and c.is_active and c.contract_type='hourly'
    and c.starts_on<=p_period_end and (c.ends_on is null or c.ends_on>=p_period_start)) then
    raise exception 'Não existe contrato por hora ativo para este projeto, cliente e período.';
  end if;
  select coalesce(jsonb_agg(jsonb_build_object('id',l.id,'minutes',l.minutes,'rate',l.billing_rate_snapshot,
    'isBillable',l.is_billable,'approvalStatus',l.approval_status,'billingStatus',l.billing_status)
    order by l.id),'[]'::jsonb)
  into result
  from public.time_logs l join public.tasks t on t.id=l.task_id
  where t.client_id=p_client_id and t.board_id=p_board_id and l.log_date between p_period_start and p_period_end
    and l.is_billable and l.approval_status='approved' and l.billing_status='unbilled';
  return result;
end $$;

create or replace function public.apply_invoice_draft_plan(
  p_client_id uuid,p_board_id uuid,p_creator_id uuid,p_period_start date,p_period_end date,p_due_date date,
  p_total numeric,p_items jsonb)
returns uuid language plpgsql security definer set search_path='' as $$
declare
  actor uuid := (select auth.uid()); draft_id uuid; contract_id uuid; reference text;
  expected_total numeric(14,2); expected_ids uuid[]; submitted_ids uuid[]; amounts_match boolean;
begin
  if actor is null or not public.is_manager() or actor is distinct from p_creator_id or not private.can_edit_board(p_board_id) then
    raise exception 'Acesso financeiro negado.' using errcode='42501';
  end if;
  if p_period_start is null or p_period_end is null or p_period_end<p_period_start then
    raise exception 'Período de faturamento inválido.';
  end if;
  if p_due_date<p_period_end then raise exception 'Vencimento não pode ser anterior ao fim do período.'; end if;

  perform pg_advisory_xact_lock(hashtext('invoice:'||p_client_id::text||':'||p_board_id::text||':'||p_period_start::text||':'||p_period_end::text));
  select c.id into contract_id from public.client_contracts c
    where c.client_id=p_client_id and c.board_id=p_board_id and c.is_active and c.contract_type='hourly'
      and c.starts_on<=p_period_end and (c.ends_on is null or c.ends_on>=p_period_start)
    order by c.starts_on desc,c.created_at desc limit 1 for share;
  if contract_id is null then raise exception 'Não existe contrato por hora ativo para este projeto, cliente e período.'; end if;

  with locked as materialized (
    select l.id,l.billing_rate_snapshot*l.minutes/60.0 as amount
    from public.time_logs l join public.tasks t on t.id=l.task_id
    where t.client_id=p_client_id and t.board_id=p_board_id and l.is_billable and l.approval_status='approved'
      and l.billing_status='unbilled' and l.log_date between p_period_start and p_period_end
    order by l.id for update of l for share of t
  ), submitted as materialized (
    select item.id,item.amount from jsonb_to_recordset(p_items) as item(id uuid,amount numeric)
  )
  select (select array_agg(id order by id) from locked),(select array_agg(id order by id) from submitted),
     (select coalesce(sum(amount),0) from locked),
     not exists(select 1 from locked l join submitted s using(id) where s.amount is distinct from round(l.amount,2))
  into expected_ids,submitted_ids,expected_total,amounts_match;
  if expected_total<=0 then raise exception 'Não existem horas aprovadas, valorizadas e não faturadas neste período.'; end if;
  if expected_ids is distinct from submitted_ids or expected_total is distinct from p_total or not amounts_match then
    raise exception 'As horas foram alteradas. Atualize o período e tente novamente.';
  end if;

  draft_id:=gen_random_uuid();
  reference:='PB-'||to_char(now(),'YYYYMMDD')||'-'||upper(substr(replace(draft_id::text,'-',''),1,6));
  insert into public.billing_invoices(id,client_id,contract_id,reference,status,period_start,period_end,due_date,
    subtotal,total,created_by,status_changed_by,status_changed_at)
  values(draft_id,p_client_id,contract_id,reference,'draft',p_period_start,p_period_end,p_due_date,
    p_total,p_total,actor,actor,now());

  insert into public.billing_invoice_items(invoice_id,time_log_id,description,minutes,unit_rate,amount)
  select draft_id,l.id,t.title||' - '||to_char(l.log_date,'DD/MM/YYYY'),l.minutes,l.billing_rate_snapshot,item.amount
  from jsonb_to_recordset(p_items) as item(id uuid,amount numeric)
  join public.time_logs l on l.id=item.id join public.tasks t on t.id=l.task_id;

  perform set_config('app.billing_operation','invoice',true);
  update public.time_logs l set billing_status='invoiced',invoice_id=draft_id
  where l.id=any(expected_ids);
  insert into public.billing_invoice_events(invoice_id,actor_id,event_type,details)
    values(draft_id,actor,'created',jsonb_build_object('board_id',p_board_id,'total',p_total));
  return draft_id;
end $$;

revoke all on function public.read_invoice_draft_logs(uuid,uuid,date,date),
  public.apply_invoice_draft_plan(uuid,uuid,uuid,date,date,date,numeric,jsonb) from public,anon;
grant execute on function public.read_invoice_draft_logs(uuid,uuid,date,date),
  public.apply_invoice_draft_plan(uuid,uuid,uuid,date,date,date,numeric,jsonb) to authenticated;
