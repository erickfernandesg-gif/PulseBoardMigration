-- O aplicativo escolhe a transição. Sob bloqueio, a RPC confere estado, autorização e aplica os efeitos financeiros.
create or replace function public.apply_invoice_status_plan(p_invoice_id uuid,p_expected_status text,p_status text)
returns void language plpgsql security definer set search_path='' as $$
declare current_status text;
begin
  if (select auth.uid()) is null or not private.can_manage_billing_invoice(p_invoice_id) then
    raise exception 'Sem permissão para alterar esta fatura.' using errcode='42501';
  end if;
  select status into current_status from public.billing_invoices where id=p_invoice_id for update;
  if not found or current_status is distinct from p_expected_status then
    raise exception 'Fatura alterada. Atualize a página.';
  end if;
  perform public.update_billing_invoice_status(p_invoice_id,p_status);
end $$;
revoke all on function public.apply_invoice_status_plan(uuid,text,text) from public,anon;
grant execute on function public.apply_invoice_status_plan(uuid,text,text) to authenticated;
