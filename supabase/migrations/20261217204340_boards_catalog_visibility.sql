create or replace function public.list_board_summaries()
returns jsonb
language sql stable security definer
set search_path = ''
as $$
  select coalesce(jsonb_agg(
    jsonb_build_object(
      'id', board.id,
      'name', board.name,
      'description', board.description,
      'status', board.status,
      'health', board.health,
      'operationProfile', board.operation_profile
    ) order by board.created_at desc, board.id
  ), '[]'::jsonb)
  from public.boards board
  where exists (
    select 1
    from public.profiles actor
    where actor.id = (select auth.uid()) and actor.is_active
  );
$$;

revoke all on function public.list_board_summaries() from public, anon, authenticated, service_role;
grant execute on function public.list_board_summaries() to authenticated;
