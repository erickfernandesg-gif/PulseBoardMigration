-- A conversão da data civil é feita no aplicativo. A sessão mantém RLS e a versão protege a edição.
create or replace function public.apply_grid_date_plan(p_id uuid,p_version bigint,p_field text,p_at timestamptz)
returns bigint language plpgsql security invoker set search_path='' as $$
declare current_version bigint;
begin
  select row_version into current_version from public.tasks where id=p_id and archived_at is null for update;
  if not found or not private.can_edit_task(p_id) then raise exception 'Atividade indisponível para edição'; end if;
  if current_version is distinct from p_version then raise exception 'Atividade alterada. Atualize a página.'; end if;

  case p_field
    when 'start' then update public.tasks set start_date=p_at where id=p_id returning row_version into strict current_version;
    when 'end' then update public.tasks set due_date=p_at where id=p_id returning row_version into strict current_version;
    else raise exception 'Campo inválido';
  end case;
  return current_version;
end $$;
revoke all on function public.apply_grid_date_plan(uuid,bigint,text,timestamptz) from public,anon;
grant execute on function public.apply_grid_date_plan(uuid,bigint,text,timestamptz) to authenticated;
