<script lang="ts">
  import Pencil from '@lucide/svelte/icons/pencil';
  import Plus from '@lucide/svelte/icons/plus';
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import {
    createShow,
    removeShowImage,
    setMembers,
    setShowImage,
    updateShow,
    type Member,
    type MemberRole,
    type Show,
    type ShowKind
  } from '#lib/api.ts';
  import CodeForm from '#lib/CodeForm.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  const kinds: ShowKind[] = ['segment', 'program'];
  const roles: MemberRole[] = ['host', 'contributor'];

  interface Form {
    /** Nul : nouvelle fiche. */
    id: string | null;
    name: string;
    kind: ShowKind;
    isActive: boolean;
    expectedSeconds: number | null;
    image: string | null;
    file?: File;
    removeImage: boolean;
    members: Member[];
    membersChanged: boolean;
  }

  let form = $state<Form>();
  let filter = $state<ShowKind>();
  const visible = $derived(data.shows.filter((show) => !filter || show.kind === filter));
  const count = (kind: ShowKind) => String(data.shows.filter((show) => show.kind === kind).length);

  function edit(show?: Show) {
    form = {
      id: show?.id ?? null,
      name: show?.name ?? '',
      kind: show?.kind ?? filter ?? 'segment',
      isActive: show?.isActive ?? true,
      expectedSeconds: show?.expectedSeconds ?? null,
      image: show?.image ?? null,
      removeImage: false,
      members: [...(show?.members ?? [])],
      membersChanged: false
    };
  }

  const has = (userId: string, role: MemberRole) =>
    !!form?.members.some((m) => m.userId === userId && m.role === role);

  function toggle(userId: string, role: MemberRole, on: boolean) {
    form!.members = form!.members.filter((m) => m.userId !== userId || m.role !== role);
    if (on) form!.members.push({ userId, role });
    form!.membersChanged = true;
  }

  // Rejouable : après la saisie d'un code, la fiche déjà créée est mise à jour, pas recréée.
  const save = () =>
    actions.run(async () => {
      const current = form!;
      const sheet = {
        name: current.name,
        kind: current.kind,
        isActive: current.isActive,
        expectedSeconds: current.expectedSeconds ?? null
      };
      if (current.id) await updateShow(current.id, sheet);
      else current.id = (await createShow(sheet)).id;
      if (current.file) await setShowImage(current.id, current.file);
      else if (current.removeImage) await removeShowImage(current.id);
      if (current.membersChanged) await setMembers(current.id, current.members);
      form = undefined;
      await invalidateAll();
    }, t('shows.saved'));

  const names = (show: Show, role: MemberRole) =>
    show.members.filter((m) => m.role === role).map((m) => m.name);
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('shows.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('shows.heading')}
    subtitle={t('shows.summary')
      .replace('{programs}', () => count('program'))
      .replace('{segments}', () => count('segment'))}
  >
    <button type="button" onclick={() => edit()}>
      <Plus size={18} strokeWidth={1.5} aria-hidden="true" />
      {t('shows.add')}
    </button>
  </PageHeader>

  <Messages {actions} />

  {#if actions.waiting}
    <div class="card">
      <CodeForm
        label={t('otp.prompt_sensitive')}
        onsubmit={actions.resume}
        oncancel={actions.cancel}
      />
    </div>
  {/if}

  {#if form}
    <form
      class="card sheet-form"
      onsubmit={(event) => {
        event.preventDefault();
        void save();
      }}
    >
      <div class="row">
        <label>{t('shows.name')} <input required maxlength="200" bind:value={form.name} /></label>
        <label>
          {t('shows.kind')}
          <select bind:value={form.kind}>
            {#each kinds as kind (kind)}
              <option value={kind}>{t(`shows.kind_${kind}`)}</option>
            {/each}
          </select>
        </label>
        <label class="check">
          <input type="checkbox" bind:checked={form.isActive} />
          {t('shows.active')}
        </label>
      </div>

      <label>
        {t('shows.expected')}
        <input type="number" min="1" max="10800" bind:value={form.expectedSeconds} />
        <small class="muted">{t('shows.expected_hint')}</small>
      </label>

      <label>
        {t('shows.image')}
        <input
          type="file"
          accept="image/png,image/jpeg,image/webp"
          onchange={(event) => (form!.file = event.currentTarget.files?.[0])}
        />
        <small class="muted">{t('shows.image_hint')}</small>
      </label>
      {#if form.image}
        <label class="check">
          <input type="checkbox" bind:checked={form.removeImage} />
          {t('shows.image_remove')}
        </label>
      {/if}

      <fieldset>
        <legend>{t('shows.members')}</legend>
        <p class="muted">{t('shows.members_hint')}</p>
        {#each data.accounts as account (account.id)}
          <div class="row member">
            <span>{account.name}</span>
            {#each roles as role (role)}
              <label class="check">
                <input
                  type="checkbox"
                  checked={has(account.id, role)}
                  onchange={(event) => toggle(account.id, role, event.currentTarget.checked)}
                />
                {t(`roles.${role}`)}
              </label>
            {/each}
          </div>
        {:else}
          <p>{t('shows.no_account')}</p>
        {/each}
      </fieldset>

      <div class="row">
        <button disabled={actions.busy}>{t('common.save')}</button>
        <button type="button" class="ghost" onclick={() => (form = undefined)}>
          {t('common.cancel')}
        </button>
      </div>
    </form>
  {/if}

  <div class="row filters" role="group" aria-label={t('shows.filter_label')}>
    <button type="button" aria-pressed={!filter} onclick={() => (filter = undefined)}>
      {t('shows.filter_all')}
    </button>
    {#each kinds as kind (kind)}
      <button type="button" aria-pressed={filter === kind} onclick={() => (filter = kind)}>
        {t(`shows.filter_${kind}`)}
      </button>
    {/each}
  </div>

  {#if visible.length === 0}
    <Empty text={t('shows.empty')} />
  {:else}
    <ul class="list-plain grid">
      {#each visible as show (show.id)}
        <li class="card row">
          {#if show.image}
            <img class="picture" src={show.image} alt="" />
          {:else}
            <span class="avatar-letter" aria-hidden="true">
              {show.name.slice(0, 1).toUpperCase()}
            </span>
          {/if}
          <strong>{show.name}</strong>
          <span class="muted">{t(`shows.kind_${show.kind}`)}</span>
          <span class={['badge', { ok: show.isActive }]}>
            {t(show.isActive ? 'shows.active' : 'shows.inactive')}
          </span>
          <button type="button" class="ghost edit" onclick={() => edit(show)}>
            <Pencil size={16} strokeWidth={1.5} aria-hidden="true" />
            {t('common.edit')}
          </button>
          <span class="people">
            {#each roles as role (role)}
              {#if names(show, role).length > 0}
                <span>{t(`roles.${role}`)} : {names(show, role).join(', ')}</span>
              {/if}
            {/each}
            {#if show.members.length === 0}
              <span class="muted">{t('shows.no_member')}</span>
            {/if}
          </span>
        </li>
      {/each}
    </ul>
  {/if}
</main>

<style>
  .sheet-form {
    display: grid;
    gap: var(--space);
  }

  fieldset {
    margin: 0;
    padding: var(--space);
    border: 1px solid var(--surface-2);
    border-radius: var(--radius-block);
  }

  .member {
    justify-content: space-between;
    padding-block: 0.25rem;
  }

  .member span {
    flex: 1 1 10rem;
  }

  .picture {
    flex: none;
    width: 40px;
    height: 40px;
    border-radius: 50%;
    object-fit: cover;
  }

  .edit {
    margin-inline-start: auto;
  }

  .people {
    display: flex;
    flex: 1 1 100%;
    flex-direction: column;
  }
</style>
