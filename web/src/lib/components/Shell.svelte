<script lang="ts">
  import Archive from '@lucide/svelte/icons/archive';
  import ChartLine from '@lucide/svelte/icons/chart-line';
  import FileMusic from '@lucide/svelte/icons/file-music';
  import FileText from '@lucide/svelte/icons/file-text';
  import Music from '@lucide/svelte/icons/music';
  import Megaphone from '@lucide/svelte/icons/megaphone';
  import Store from '@lucide/svelte/icons/store';
  import AudioLines from '@lucide/svelte/icons/audio-lines';
  import Bell from '@lucide/svelte/icons/bell';
  import CalendarClock from '@lucide/svelte/icons/calendar-clock';
  import CalendarCheck from '@lucide/svelte/icons/calendar-check';
  import CalendarDays from '@lucide/svelte/icons/calendar-days';
  import DoorOpen from '@lucide/svelte/icons/door-open';
  import Clapperboard from '@lucide/svelte/icons/clapperboard';
  import SlidersHorizontal from '@lucide/svelte/icons/sliders-horizontal';
  import Scale from '@lucide/svelte/icons/scale';
  import Ellipsis from '@lucide/svelte/icons/ellipsis';
  import KeyRound from '@lucide/svelte/icons/key-round';
  import History from '@lucide/svelte/icons/history';
  import House from '@lucide/svelte/icons/house';
  import ListChecks from '@lucide/svelte/icons/list-checks';
  import ListOrdered from '@lucide/svelte/icons/list-ordered';
  import LogOut from '@lucide/svelte/icons/log-out';
  import ListMusic from '@lucide/svelte/icons/list-music';
  import MicVocal from '@lucide/svelte/icons/mic-vocal';
  import Plus from '@lucide/svelte/icons/plus';
  import Disc3 from '@lucide/svelte/icons/disc-3';
  import MonitorSpeaker from '@lucide/svelte/icons/monitor-speaker';
  import Radio from '@lucide/svelte/icons/radio';
  import Settings from '@lucide/svelte/icons/settings';
  import ShieldCheck from '@lucide/svelte/icons/shield-check';
  import SunMoon from '@lucide/svelte/icons/sun-moon';
  import Users from '@lucide/svelte/icons/users';
  import type { Snippet } from 'svelte';
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import { ApiError, logout, onAir, type OnAir, type Session } from '#lib/api.ts';
  import { stationClock } from '#lib/clock.ts';
  import AppearanceSelect from '#lib/components/AppearanceSelect.svelte';
  import Brand from '#lib/components/Brand.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageSearch from '#lib/components/PageSearch.svelte';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import {
    isAdmin,
    mobileNav,
    navItems,
    type NavItem,
    type NavSection,
    railGroups,
    route,
    tabItems
  } from '#lib/nav.ts';
  import type { Branding } from '#lib/station.ts';

  interface Props {
    branding: Branding;
    session: Session;
    unread: number;
    children: Snippet;
  }

  let { branding, session, unread, children }: Props = $props();

  const icons = {
    '/': House,
    '/sounds': AudioLines,
    '/segments': CalendarClock,
    '/voice-tracks': MicVocal,
    '/prepared-shows': ListMusic,
    '/recorded-shows': Disc3,
    '/montage': SlidersHorizontal,
    '/schedule': CalendarDays,
    '/planning': CalendarCheck,
    '/studio': DoorOpen,
    '/rundowns': ListOrdered,
    '/on-air': Radio,
    '/archive': Archive,
    '/statistics': ChartLine,
    '/reports': FileText,
    '/air-log': FileMusic,
    '/library': Music,
    '/campaigns': Megaphone,
    '/advertisers': Store,
    '/ad-breaks': Clapperboard,
    '/ad-rules': Scale,
    '/notifications': Bell,
    '/security': ShieldCheck,
    '/accounts': Users,
    '/shows': MicVocal,
    '/devices': MonitorSpeaker,
    '/keys': KeyRound,
    '/audit': History,
    '/settings/station': Settings,
    '/settings/setup': ListChecks
  };

  const sectionIcons = {
    home: House,
    antenna: Radio,
    production: AudioLines,
    ads: Megaphone,
    admin: Settings
  };
  const sectionLabel = (section: NavSection | null) =>
    t(
      section === null
        ? 'nav.home'
        : section === 'admin'
          ? 'nav.section_admin_short'
          : `nav.section_${section}`
    );

  let error = $state('');
  let now = $state.raw(new Date());
  let more = $state<HTMLElement>();

  const items = $derived(navItems(session));
  const mobile = $derived(mobileNav(items));
  const groups = $derived(railGroups(items));
  // Une page sous une rubrique (playlists de la bibliothèque) garde la rubrique allumée.
  const active = $derived(
    items.findIndex((item) => {
      const path = resolve(route(item.path));
      return page.url.pathname === path || page.url.pathname.startsWith(`${path}/`);
    })
  );
  const current = $derived(active >= 0 ? items[active] : undefined);
  const tabs = $derived(tabItems(items, current));
  const clock = $derived(stationClock(now, branding.timeZone));

  let playing = $state.raw<OnAir>();

  // Relu toutes les 15 s. Diffusion injoignable : la barre n'affirme rien.
  $effect(() => {
    if (session.otpSetupRequired || session.roles.length === 0) return;
    const read = () =>
      onAir()
        .then((value) => (playing = value))
        .catch(() => (playing = undefined));
    void read();
    const timer = setInterval(() => void read(), 15_000);
    return () => clearInterval(timer);
  });

  $effect(() => {
    const timer = setInterval(() => (now = new Date()), 10_000);
    return () => clearInterval(timer);
  });

  // Révélation après la connexion : une fois, posée par la page de connexion.
  function reveal(element: HTMLElement) {
    try {
      if (sessionStorage.getItem('reveal')) element.classList.add('reveal');
      sessionStorage.removeItem('reveal');
    } catch {
      // Stockage refusé : pas d'animation.
    }
  }

  async function leave() {
    error = '';
    try {
      await logout();
    } catch (cause) {
      // Session déjà fermée : le résultat voulu est atteint.
      if (!(cause instanceof ApiError && cause.status === 401)) {
        error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
        return;
      }
    }
    await goto(resolve('/login'), { invalidateAll: true });
  }
</script>

{#snippet link(item: NavItem, short = false)}
  {const Icon = $derived(icons[item.path])}
  <a href={resolve(route(item.path))} aria-current={items[active] === item ? 'page' : undefined}>
    <Icon size={22} strokeWidth={1.5} aria-hidden="true" />
    <span class="label">{t((short && item.short) || item.label)}</span>
  </a>
{/snippet}

<div class="shell" {@attach reveal}>
  <nav class="rail" aria-label={t('nav.label')}>
    <a class="home" href={resolve('/')}><Brand {branding} compact /></a>
    <div class="entries">
      {#each groups as group (group.section)}
        {const Icon = $derived(sectionIcons[group.section ?? 'home'])}
        <a
          href={resolve(route(group.items[0]!.path))}
          aria-current={current && group.items.includes(current) ? 'true' : undefined}
        >
          <Icon size={24} strokeWidth={1.5} aria-hidden="true" />
          <span class="label">{sectionLabel(group.section)}</span>
        </a>
      {/each}
    </div>
    <div class="bottom">
      <button type="button" popovertarget="appearance">
        <SunMoon size={22} strokeWidth={1.5} aria-hidden="true" />
        <span class="label">{t('appearance.label')}</span>
      </button>
      <button type="button" onclick={leave}>
        <LogOut size={22} strokeWidth={1.5} aria-hidden="true" />
        <span class="label">{t('home.logout')}</span>
      </button>
    </div>
  </nav>

  <div id="appearance" class="sheet" popover>
    <AppearanceSelect />
  </div>

  <div class="column">
    <header class="card">
      <nav class="tabs" aria-label={t('nav.tabs')}>
        {#each tabs as item (item.path)}
          <a href={resolve(route(item.path))} aria-current={item === current ? 'page' : undefined}>
            {t(item.label)}
          </a>
        {/each}
      </nav>
      <div class="tools">
        {#if playing?.isLive || playing?.title}
          <a class="air" href={resolve('/on-air')}>
            <span class={['badge', { live: playing.isLive }]}>
              <Radio size={14} aria-hidden="true" />
              {t(playing.isLive ? 'dashboard.live' : 'dashboard.on_air')}
            </span>
            <span class="song">
              {[playing.artist, playing.title].filter(Boolean).join(' · ')}
            </span>
          </a>
        {/if}
        <PageSearch {items} />
        <span class="time">
          {clock.time}
          <small class="muted">{clock.elsewhere ? t('topbar.station_time') : clock.date}</small>
        </span>
        {#if items.some((item) => item.path === '/sounds')}
          <a class="button deposit" href={resolve('/sounds')}>
            <Plus size={18} aria-hidden="true" />
            {t('topbar.deposit')}
          </a>
        {/if}
        {#if !session.otpSetupRequired}
          <a
            class="round"
            href={resolve('/notifications')}
            aria-label={t('topbar.unread').replace('{count}', () => String(unread))}
          >
            <Bell size={20} strokeWidth={1.5} aria-hidden="true" />
            {#if unread > 0}
              <span class="count" aria-hidden="true">{unread}</span>
            {/if}
          </a>
        {/if}
        {#if isAdmin(session)}
          <a class="round" href={resolve('/settings/station')} aria-label={t('station.heading')}>
            <Settings size={20} strokeWidth={1.5} aria-hidden="true" />
          </a>
        {/if}
        <a class="round avatar" href={resolve('/security')} aria-label={t('topbar.account')}>
          {session.name.slice(0, 1).toUpperCase()}
        </a>
      </div>
    </header>

    {#if error}
      <Notice kind="error">{error}</Notice>
    {/if}
    {#key page.url.pathname}
      {@render children()}
    {/key}
  </div>

  <nav class="bar" aria-label={t('nav.label')}>
    {#each mobile.bar as item (item.path)}
      {@render link(item, true)}
    {/each}
    <button type="button" popovertarget="more">
      <Ellipsis size={22} strokeWidth={1.5} aria-hidden="true" />
      <span class="label">{t('nav.more')}</span>
    </button>
  </nav>

  <div id="more" class="sheet" popover bind:this={more}>
    <!-- Le panneau se referme dès qu'on choisit une page. -->
    <!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_static_element_interactions -->
    <div class="list" onclick={() => more?.hidePopover()}>
      {#each mobile.more as item (item.path)}
        {@render link(item)}
      {/each}
    </div>
    <AppearanceSelect />
    <button type="button" class="ghost" onclick={leave}>
      <LogOut size={20} strokeWidth={1.5} aria-hidden="true" />
      {t('home.logout')}
    </button>
  </div>
</div>

<style>
  .shell {
    display: grid;
    grid-template-columns: auto minmax(0, 1fr);
    gap: var(--space);
    padding: var(--space);
  }

  .shell:global(.reveal) {
    animation: reveal 600ms ease-out;
  }

  @keyframes reveal {
    from {
      clip-path: circle(0 at 50% 50%);
    }
    to {
      clip-path: circle(100% at 50% 50%);
    }
  }

  .rail {
    position: sticky;
    top: var(--space);
    z-index: 2;
    display: flex;
    flex-direction: column;
    gap: var(--space);
    width: 6rem;
    height: calc(100vh - 2 * var(--space));
    box-sizing: border-box;
    padding: 10px 6px;
    overflow: hidden auto;
    border-radius: var(--radius-card);
    background: var(--surface-1);
    box-shadow: 0 8px 24px color-mix(in srgb, var(--color-secondary) 8%, transparent);
  }

  .home {
    display: flex;
    justify-content: center;
    padding-block: 4px;
  }

  .entries,
  .bottom {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }

  .bottom {
    margin-top: auto;
  }

  .rail .entries a,
  .rail button {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    flex: none;
    gap: 2px;
    min-height: 58px;
    padding: 4px 2px;
    border: none;
    border-radius: var(--radius-block);
    background: transparent;
    color: var(--text-muted);
    font-size: 0.72rem;
    line-height: 1.2;
    text-align: center;
    text-decoration: none;
    transition:
      transform 180ms ease,
      box-shadow 180ms ease,
      color 180ms ease;
  }

  .rail .entries a:hover,
  .rail button:hover {
    background: var(--surface-2);
    transform: translateY(-2px);
  }

  .rail .entries a[aria-current] {
    background: var(--surface-1);
    box-shadow: 0 8px 20px color-mix(in srgb, var(--color-primary) 28%, transparent);
    color: var(--color-accent-text);
    font-weight: 600;
  }

  .column {
    min-width: 0;
  }

  header {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: var(--space);
    margin-block: 0 var(--space);
    padding-block: 0.75rem;
  }

  .tabs {
    display: flex;
    flex-wrap: wrap;
    gap: 0.25rem 1rem;
  }

  .tabs a {
    padding-block: 0.4rem;
    border-bottom: 2px solid transparent;
    color: var(--text-muted);
    text-decoration: none;
    transition:
      color 180ms ease,
      border-color 180ms ease;
  }

  .tabs a:hover {
    color: var(--text);
  }

  .tabs a[aria-current='page'] {
    border-color: var(--color-accent-text);
    color: var(--color-accent-text);
    font-weight: 600;
  }

  .tools {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.5rem;
    margin-inline-start: auto;
  }

  .air {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    max-width: 14rem;
    color: var(--text-muted);
    text-decoration: none;
  }

  .air .badge {
    flex: none;
  }

  .air .live {
    background: color-mix(in srgb, var(--state-alert) 14%, var(--surface-1));
  }

  .song {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .time {
    display: flex;
    flex-direction: column;
    align-items: flex-end;
    font-variant-numeric: tabular-nums;
    line-height: 1.2;
  }

  .round {
    position: relative;
    display: grid;
    place-items: center;
    width: 40px;
    height: 40px;
    border-radius: 50%;
    background: var(--surface-1);
    color: var(--text);
    text-decoration: none;
  }

  .avatar {
    background: var(--color-secondary);
    color: var(--on-secondary);
  }

  .count {
    position: absolute;
    top: -4px;
    right: -4px;
    min-width: 1.4em;
    border-radius: 999px;
    background: var(--color-primary-strong);
    color: var(--on-primary);
    font-size: 0.75rem;
    text-align: center;
  }

  .bar {
    display: none;
  }

  .list {
    display: grid;
    gap: 4px;
  }

  .sheet a {
    display: flex;
    align-items: center;
    gap: 0.75rem;
    min-height: 44px;
    color: var(--text);
    text-decoration: none;
  }

  #appearance {
    inset: auto auto var(--space) calc(var(--space) + 6.5rem);
  }

  @media print {
    .shell {
      display: block;
      padding: 0;
    }

    .rail,
    .bar,
    header {
      display: none;
    }
  }

  @media (max-width: 48rem) {
    .shell {
      grid-template-columns: minmax(0, 1fr);
      padding-bottom: 96px;
    }

    .rail {
      display: none;
    }

    .tabs {
      flex-wrap: nowrap;
      width: 100%;
      overflow-x: auto;
      white-space: nowrap;
    }

    .song,
    .deposit {
      display: none;
    }

    .bar {
      position: fixed;
      inset: auto 8px 8px;
      z-index: 2;
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(0, 1fr));
      grid-auto-flow: column;
      grid-auto-columns: 1fr;
      padding: 6px;
      border-radius: 28px;
      background: var(--surface-1);
      box-shadow: 0 8px 24px color-mix(in srgb, var(--color-secondary) 20%, transparent);
    }

    .bar :is(a, button) {
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      min-width: 0;
      min-height: 52px;
      padding: 0;
      border: none;
      border-radius: 999px;
      background: transparent;
      color: var(--text-muted);
      font-size: 0.7rem;
      text-align: center;
      text-decoration: none;
    }

    .bar .label {
      overflow: hidden;
      max-width: 100%;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .bar a[aria-current='page'] {
      background: var(--color-primary-strong);
      color: var(--on-primary);
    }

    #more {
      inset: auto 8px 84px;
    }
  }
</style>
