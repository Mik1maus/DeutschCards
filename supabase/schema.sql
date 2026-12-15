-- ============================================================================
-- ФАЙЛ: supabase/schema.sql
-- ЗАЧЕМ НУЖЕН: Полная схема базы данных и система безопасности (RLS) для
-- бесплатного облака Supabase (выдерживает до 50 000 пользователей за 0$).
--
-- КАК ПРИМЕНИТЬ (1 клик):
--   1. Открой свой проект в Supabase -> слева выбери "SQL Editor".
--   2. Нажми "New query", вставь весь этот файл целиком и нажми "Run".
-- Скрипт идемпотентный: его безопасно запускать повторно.
-- ============================================================================

create extension if not exists pgcrypto;

-- ----------------------------------------------------------------------------
-- 1. ТАБЛИЦЫ
-- ----------------------------------------------------------------------------

-- Учебные группы (например, «Курсы немецкого A2»)
create table if not exists public.groups (
  id uuid primary key default gen_random_uuid(),
  name text not null check (char_length(trim(name)) between 2 and 80),
  invite_code text not null unique,
  created_by uuid not null references auth.users(id) on delete cascade,
  created_at timestamptz not null default now()
);

-- Профили пользователей (связывают аккаунт, имя, группу и роль admin/student)
create table if not exists public.profiles (
  id uuid primary key references auth.users(id) on delete cascade,
  display_name text not null default 'Студент',
  group_id uuid references public.groups(id) on delete set null,
  role text not null default 'student' check (role in ('admin', 'student')),
  created_at timestamptz not null default now()
);

-- Словарь карточек: и общие слова группы (is_personal = false), и личные слова ученика (is_personal = true)
create table if not exists public.cards (
  id uuid primary key default gen_random_uuid(),
  group_id uuid not null references public.groups(id) on delete cascade,
  created_by uuid not null references auth.users(id) on delete cascade,
  is_personal boolean not null default false,
  part_of_speech text not null default 'noun' check (part_of_speech in ('noun', 'verb', 'adjective', 'phrase', 'other')),
  article text not null default '' check (article in ('der', 'die', 'das', 'die_pl', '')),
  word text not null check (char_length(trim(word)) > 0),
  plural_form text not null default '',
  verb_forms text not null default '',
  grammar_note text not null default '',
  translation_ru text not null check (char_length(trim(translation_ru)) > 0),
  translations jsonb not null default '{}'::jsonb,
  example_de text not null default '',
  example_ru text not null default '',
  cefr_level text not null default 'A1',
  category text not null default 'Общее',
  notes text not null default '',
  source text not null default 'manual',
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);

-- Безопасное добавление колонки translations, если таблица уже была создана раньше
alter table public.cards add column if not exists translations jsonb not null default '{}'::jsonb;

create index if not exists idx_cards_group_id on public.cards(group_id);
create index if not exists idx_cards_personal_owner on public.cards(created_by) where is_personal = true;

-- Предложенные одногруппниками слова с урока (ждут одобрения Админа)
create table if not exists public.word_suggestions (
  id uuid primary key default gen_random_uuid(),
  group_id uuid not null references public.groups(id) on delete cascade,
  suggested_by uuid not null references auth.users(id) on delete cascade,
  suggested_by_name text not null default 'Одногруппник',
  part_of_speech text not null default 'noun' check (part_of_speech in ('noun', 'verb', 'adjective', 'phrase', 'other')),
  article text not null default '' check (article in ('der', 'die', 'das', 'die_pl', '')),
  word text not null check (char_length(trim(word)) > 0),
  plural_form text not null default '',
  verb_forms text not null default '',
  translation_ru text not null check (char_length(trim(translation_ru)) > 0),
  example_de text not null default '',
  example_ru text not null default '',
  cefr_level text not null default 'A1',
  category text not null default 'С урока',
  status text not null default 'pending' check (status in ('pending', 'approved', 'rejected')),
  admin_comment text not null default '',
  approved_card_id uuid references public.cards(id) on delete set null,
  reviewed_by uuid references auth.users(id) on delete set null,
  reviewed_at timestamptz,
  created_at timestamptz not null default now()
);

create index if not exists idx_suggestions_group_status on public.word_suggestions(group_id, status);

-- Личный прогресс повторения (SRS): строго отдельный для каждого пользователя!
create table if not exists public.study_progress (
  user_id uuid not null references auth.users(id) on delete cascade,
  card_id uuid not null references public.cards(id) on delete cascade,
  box_level int not null default 0 check (box_level between 0 and 6),
  repetition_count int not null default 0 check (repetition_count >= 0),
  lapse_count int not null default 0 check (lapse_count >= 0),
  ease_factor double precision not null default 2.50 check (ease_factor between 1.30 and 3.00),
  interval_days int not null default 0 check (interval_days >= 0),
  next_review_at timestamptz not null default now(),
  last_reviewed_at timestamptz,
  total_reviews int not null default 0 check (total_reviews >= 0),
  correct_reviews int not null default 0 check (correct_reviews >= 0),
  updated_at timestamptz not null default now(),
  primary key (user_id, card_id)
);

-- ----------------------------------------------------------------------------
-- 2. ТРИГГЕР: АВТОСОЗДАНИЕ ПРОФИЛЯ ПРИ РЕГИСТРАЦИИ
-- ----------------------------------------------------------------------------

create or replace function public.handle_new_user()
returns trigger
language plpgsql
security definer
set search_path = public
as $$
begin
  insert into public.profiles (id, display_name, role)
  values (
    new.id,
    coalesce(nullif(trim(new.raw_user_meta_data->>'display_name'), ''), split_part(new.email, '@', 1), 'Студент'),
    'student'
  )
  on conflict (id) do nothing;
  return new;
end;
$$;

drop trigger if exists on_auth_user_created on auth.users;
create trigger on_auth_user_created
  after insert on auth.users
  for each row execute function public.handle_new_user();

-- ----------------------------------------------------------------------------
-- 3. ХЕЛПЕРЫ ДЛЯ RLS БЕЗ РЕКУРСИИ И ГЕНЕРАТОР ИНВАЙТ-КОДА DE-XXXX-XXXX
-- ----------------------------------------------------------------------------

create or replace function public.my_group_id()
returns uuid
language sql
stable
security definer
set search_path = public
as $$
  select group_id from public.profiles where id = auth.uid();
$$;

create or replace function public.my_group_role()
returns text
language sql
stable
security definer
set search_path = public
as $$
  select role from public.profiles where id = auth.uid();
$$;

-- Генерирует криптостойкий код вида DE-7K4M-9P2X (без путаницы 0/O и 1/I)
create or replace function public.generate_invite_code()
returns text
language plpgsql
volatile
security definer
set search_path = public
as $$
declare
  alphabet constant text := '23456789ABCDEFGHJKLMNPQRSTUVWXYZ';
  raw_bytes bytea := gen_random_bytes(8);
  part1 text := '';
  part2 text := '';
  i int;
begin
  for i in 0..3 loop
    part1 := part1 || substr(alphabet, (get_byte(raw_bytes, i) % length(alphabet)) + 1, 1);
  end loop;
  for i in 4..7 loop
    part2 := part2 || substr(alphabet, (get_byte(raw_bytes, i) % length(alphabet)) + 1, 1);
  end loop;
  return 'DE-' || part1 || '-' || part2;
end;
$$;

-- ----------------------------------------------------------------------------
-- 4. АТОМАРНЫЕ RPC-ФУНКЦИИ (вызываются из C# SupabaseApiClient)
-- ----------------------------------------------------------------------------

-- Создание своей учебной группы (создатель автоматически становится Admin)
create or replace function public.create_course_group(
  p_group_name text,
  p_display_name text default null
)
returns jsonb
language plpgsql
security definer
set search_path = public
as $$
declare
  v_uid uuid := auth.uid();
  v_group_id uuid;
  v_code text;
begin
  if v_uid is null then
    raise exception 'Требуется вход в аккаунт';
  end if;

  if char_length(trim(coalesce(p_group_name, ''))) < 2 then
    raise exception 'Название группы должно быть не короче 2 символов';
  end if;

  v_code := public.generate_invite_code();

  insert into public.groups (name, invite_code, created_by)
  values (trim(p_group_name), v_code, v_uid)
  returning id into v_group_id;

  insert into public.profiles (id, display_name, group_id, role)
  values (
    v_uid,
    coalesce(nullif(trim(p_display_name), ''), 'Админ'),
    v_group_id,
    'admin'
  )
  on conflict (id) do update
    set group_id = v_group_id,
        role = 'admin',
        display_name = coalesce(nullif(trim(p_display_name), ''), public.profiles.display_name);

  return jsonb_build_object(
    'group_id', v_group_id,
    'group_name', trim(p_group_name),
    'invite_code', v_code,
    'role', 'admin'
  );
end;
$$;

-- Вход одногруппника в группу по инвайт-коду DE-XXXX-XXXX (получает роль Student)
create or replace function public.join_group_by_invite(
  p_invite_code text,
  p_display_name text default null
)
returns jsonb
language plpgsql
security definer
set search_path = public
as $$
declare
  v_uid uuid := auth.uid();
  v_group public.groups%rowtype;
  v_role text;
begin
  if v_uid is null then
    raise exception 'Требуется вход в аккаунт';
  end if;

  select * into v_group
  from public.groups
  where upper(invite_code) = upper(trim(coalesce(p_invite_code, '')));

  if not found then
    raise exception 'Неверный код приглашения группы';
  end if;

  -- Если сам создатель повторно вводит код — оставляем ему роль admin
  v_role := case when v_group.created_by = v_uid then 'admin' else 'student' end;

  insert into public.profiles (id, display_name, group_id, role)
  values (
    v_uid,
    coalesce(nullif(trim(p_display_name), ''), 'Одногруппник'),
    v_group.id,
    v_role
  )
  on conflict (id) do update
    set group_id = v_group.id,
        role = v_role,
        display_name = coalesce(nullif(trim(p_display_name), ''), public.profiles.display_name);

  return jsonb_build_object(
    'group_id', v_group.id,
    'group_name', v_group.name,
    'role', v_role
  );
end;
$$;

-- Перегенерация инвайт-кода (если код случайно утёк — старый сразу перестаёт работать)
create or replace function public.regenerate_group_invite_code()
returns jsonb
language plpgsql
security definer
set search_path = public
as $$
declare
  v_gid uuid := public.my_group_id();
  v_new_code text;
begin
  if auth.uid() is null or v_gid is null or public.my_group_role() <> 'admin' then
    raise exception 'Только админ группы может обновить код приглашения';
  end if;

  v_new_code := public.generate_invite_code();

  update public.groups
  set invite_code = v_new_code
  where id = v_gid;

  return jsonb_build_object('group_id', v_gid, 'invite_code', v_new_code);
end;
$$;

-- Одобрение предложенного учеником слова -> атомарное добавление в общую колоду группы
create or replace function public.approve_word_suggestion(
  p_suggestion_id uuid,
  p_part_of_speech text default null,
  p_article text default null,
  p_word text default null,
  p_plural_form text default null,
  p_verb_forms text default null,
  p_translation_ru text default null,
  p_example_de text default null,
  p_example_ru text default null,
  p_cefr_level text default null,
  p_category text default null
)
returns public.cards
language plpgsql
security definer
set search_path = public
as $$
declare
  v_uid uuid := auth.uid();
  v_gid uuid := public.my_group_id();
  v_sug public.word_suggestions%rowtype;
  v_card public.cards%rowtype;
begin
  if v_uid is null or v_gid is null or public.my_group_role() <> 'admin' then
    raise exception 'Только админ может одобрять предложенные слова';
  end if;

  select * into v_sug
  from public.word_suggestions
  where id = p_suggestion_id and group_id = v_gid and status = 'pending';

  if not found then
    raise exception 'Предложение не найдено или уже обработано';
  end if;

  insert into public.cards (
    group_id, created_by, is_personal, part_of_speech, article, word,
    plural_form, verb_forms, translation_ru, example_de, example_ru,
    cefr_level, category, source
  )
  values (
    v_gid,
    v_uid,
    false,
    coalesce(nullif(trim(p_part_of_speech), ''), v_sug.part_of_speech),
    coalesce(p_article, v_sug.article),
    coalesce(nullif(trim(p_word), ''), v_sug.word),
    coalesce(p_plural_form, v_sug.plural_form),
    coalesce(p_verb_forms, v_sug.verb_forms),
    coalesce(nullif(trim(p_translation_ru), ''), v_sug.translation_ru),
    coalesce(p_example_de, v_sug.example_de),
    coalesce(p_example_ru, v_sug.example_ru),
    coalesce(nullif(trim(p_cefr_level), ''), v_sug.cefr_level),
    coalesce(nullif(trim(p_category), ''), v_sug.category),
    'suggestion'
  )
  returning * into v_card;

  update public.word_suggestions
  set status = 'approved',
      approved_card_id = v_card.id,
      reviewed_by = v_uid,
      reviewed_at = now()
  where id = v_sug.id;

  return v_card;
end;
$$;

-- ----------------------------------------------------------------------------
-- 5. ВКЛЮЧАЕМ ROW LEVEL SECURITY (RLS) — ЖЕЛЕЗНАЯ ЗАЩИТА ДАННЫХ
-- ----------------------------------------------------------------------------

alter table public.groups enable row level security;
alter table public.profiles enable row level security;
alter table public.cards enable row level security;
alter table public.word_suggestions enable row level security;
alter table public.study_progress enable row level security;

-- GROUPS: видеть можно только свою группу (чужие группы невидимы!)
drop policy if exists "groups_select_member" on public.groups;
create policy "groups_select_member" on public.groups
  for select to authenticated
  using (id = public.my_group_id());

-- PROFILES: каждый читает и редактирует только свой профиль (роль напрямую менять нельзя)
drop policy if exists "profiles_select_own" on public.profiles;
create policy "profiles_select_own" on public.profiles
  for select to authenticated
  using (id = auth.uid());

drop policy if exists "profiles_update_own_name" on public.profiles;
create policy "profiles_update_own_name" on public.profiles
  for update to authenticated
  using (id = auth.uid())
  with check (id = auth.uid() and role = public.my_group_role() and group_id is not distinct from public.my_group_id());

-- CARDS:
-- 1) Читать: общие слова своей группы + свои личные слова (чужие личные скрыты!)
drop policy if exists "cards_select_group_or_personal" on public.cards;
create policy "cards_select_group_or_personal" on public.cards
  for select to authenticated
  using (
    group_id = public.my_group_id()
    and (is_personal = false or created_by = auth.uid())
  );

-- 2) Добавлять: Админ может добавлять общие и личные; Ученик — ТОЛЬКО личные (is_personal = true)
drop policy if exists "cards_insert_policy" on public.cards;
create policy "cards_insert_policy" on public.cards
  for insert to authenticated
  with check (
    group_id = public.my_group_id()
    and created_by = auth.uid()
    and (
      is_personal = true
      or public.my_group_role() = 'admin'
    )
  );

-- 3) Редактировать/удалять: Админ — любые общие в группе + свои; Ученик — только свои личные
drop policy if exists "cards_update_policy" on public.cards;
create policy "cards_update_policy" on public.cards
  for update to authenticated
  using (
    group_id = public.my_group_id()
    and (
      (is_personal = true and created_by = auth.uid())
      or (is_personal = false and public.my_group_role() = 'admin')
    )
  );

drop policy if exists "cards_delete_policy" on public.cards;
create policy "cards_delete_policy" on public.cards
  for delete to authenticated
  using (
    group_id = public.my_group_id()
    and (
      (is_personal = true and created_by = auth.uid())
      or (is_personal = false and public.my_group_role() = 'admin')
    )
  );

-- WORD SUGGESTIONS:
-- Ученик видит свои предложения и может предлагать новые; Админ видит и модерирует все в группе
drop policy if exists "suggestions_select" on public.word_suggestions;
create policy "suggestions_select" on public.word_suggestions
  for select to authenticated
  using (
    group_id = public.my_group_id()
    and (suggested_by = auth.uid() or public.my_group_role() = 'admin')
  );

drop policy if exists "suggestions_insert" on public.word_suggestions;
create policy "suggestions_insert" on public.word_suggestions
  for insert to authenticated
  with check (
    group_id = public.my_group_id()
    and suggested_by = auth.uid()
    and status = 'pending'
  );

drop policy if exists "suggestions_update_admin" on public.word_suggestions;
create policy "suggestions_update_admin" on public.word_suggestions
  for update to authenticated
  using (group_id = public.my_group_id() and public.my_group_role() = 'admin');

-- STUDY PROGRESS: строго приватный прогресс каждого пользователя
drop policy if exists "progress_all_own" on public.study_progress;
create policy "progress_all_own" on public.study_progress
  for all to authenticated
  using (user_id = auth.uid())
  with check (user_id = auth.uid());
