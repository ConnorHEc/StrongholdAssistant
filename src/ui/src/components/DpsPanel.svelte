<script lang="ts">
  // 2026-11-30 增补：场上干员理论 DPS。宿主在场上、对局、我的干员变化时重算并推送（dps），
  // 每人一条横条，按来源分三段：自身（面板、潜能、天赋、技能均摊）、盟约·光环、装备；可切参照敌人
  import { onMount } from 'svelte'
  import { slide } from 'svelte/transition'
  import { cubicOut } from 'svelte/easing'
  import { api, type DpsResult } from '../lib/api'
  import SectionHeader from './SectionHeader.svelte'
  import Seg from './Seg.svelte'

  let data = $state<DpsResult | null>(null)
  onMount(() => {
    // 旧宿主没有 dps 接口：当作没有
    api.dps?.().then((d) => (data = d), () => {})
    return api.onDps?.((d) => (data = d))
  })

  const LS = 'sa_dpspanel'
  const saved = (() => {
    try {
      return JSON.parse(localStorage.getItem(LS) ?? '{}') as { folded?: boolean; target?: string; notes?: boolean }
    } catch {
      return {}
    }
  })()
  let folded = $state(saved.folded ?? false)
  let target = $state(saved.target ?? 'round')
  let notes = $state(saved.notes ?? false)
  $effect(() => {
    try {
      localStorage.setItem(LS, JSON.stringify({ folded, target, notes }))
    } catch {}
  })

  const SHORT: Record<string, string> = { round: '本回合', dummy: '木桩', armored: '高防', resistant: '高法抗' }
  const targets = $derived(data?.targets ?? [])
  /** 选中的参照敌人在 targets 里的位置；没有「本回合」（回合未知）时退到第一个 */
  const ti = $derived(Math.max(0, targets.findIndex((t) => t.id === target)))
  const rows = $derived(
    (data?.operators ?? [])
      .map((o) => ({ o, v: o.vs[ti] }))
      .filter((r) => r.v)
      .sort((a, b) => (a.o.damage === '治疗' ? 1 : 0) - (b.o.damage === '治疗' ? 1 : 0) || b.v.total - a.v.total),
  )
  const max = $derived(Math.max(1, ...rows.map((r) => r.v.total)))
  const teamDps = $derived(rows.filter((r) => r.o.damage !== '治疗').reduce((s, r) => s + r.v.total, 0))
  const fmt = (n: number) => (Math.abs(n) >= 10000 ? `${(n / 1000).toFixed(1)}k` : `${Math.round(n)}`)
  const pct = (n: number) => `${Math.max(0, (n / max) * 100)}%`
  const tip = (r: (typeof rows)[number]) =>
    `${r.o.owner ? `${r.o.owner} 的召唤物\n` : ''}自身 ${fmt(r.v.base)} + 盟约·光环 ${fmt(r.v.lineup)} + 装备 ${fmt(r.v.equipment)} = ${fmt(r.v.total)}` +
    `${r.o.damage === '治疗' ? '（每秒治疗）' : ''}\n攻击力 ${r.o.baseAtk} → ${r.o.atk}（不含技能）· 每秒 ${r.o.attacksPerSecond} 次` +
    (r.o.reach ? `\n${r.o.reach}（数值按单体算）` : '')
</script>

{#if data}
  <section class="dps">
    <SectionHeader title="干员 DPS" en="DAMAGE PER SECOND" tag={`合计 ${fmt(teamDps)}`} ontoggle={() => (folded = !folded)} {folded} />
    {#if !folded}
      <div class="body" transition:slide={{ duration: 180, easing: cubicOut }}>
        {#if targets.length > 1}
          <div title={targets[ti]?.label}>
            <Seg items={targets.map((t) => ({ id: t.id, label: SHORT[t.id] ?? t.label }))} value={targets[ti]?.id ?? target} onchange={(v) => (target = v)} height={24} />
          </div>
          <div class="target">{targets[ti]?.label}</div>
        {/if}
        <ul>
          {#each rows as r (r.o.operator + r.o.cell.col + ':' + r.o.cell.row)}
            <li title={tip(r)} class:summon={!!r.o.owner}>
              <span class="name">
                {#if r.o.owner}<small>↳</small>{/if}{r.o.operator}
              </span>
              <span class="kind" data-k={r.o.damage}>{r.o.damage}</span>
              <span class="bar">
                <i class="base" style:width={pct(r.v.base)}></i><i class="lineup" style:width={pct(r.v.lineup)}></i><i class="equip" style:width={pct(r.v.equipment)}></i>
              </span>
              <b class="num">{fmt(r.v.total)}</b>
            </li>
          {:else}
            <li class="empty">场上的人都没有计算资料</li>
          {/each}
        </ul>
        <div class="legend">
          <span><i class="base"></i>自身</span><span><i class="lineup"></i>盟约·光环</span><span><i class="equip"></i>装备</span>
          <button class="how" onclick={() => (notes = !notes)}>{notes ? '收起' : '怎么算的'}</button>
        </div>
        {#if notes}
          <ul class="notes" transition:slide={{ duration: 150 }}>
            {#each data.assumptions as a}<li>{a}</li>{/each}
          </ul>
        {/if}
      </div>
    {/if}
  </section>
{/if}

<style>
  .body {
    padding: 6px 8px 8px;
    background: var(--bg-1);
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .target {
    font-size: var(--fs-sm);
    color: var(--fg-4);
  }
  ul {
    list-style: none;
    margin: 0;
    padding: 0;
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  li {
    display: grid;
    grid-template-columns: 5.5em 2.4em 1fr 3.6em;
    align-items: center;
    gap: 6px;
    font-size: var(--fs-sm);
    color: var(--fg-2);
  }
  li.summon {
    color: var(--fg-3);
  }
  li.empty {
    display: block;
    color: var(--fg-4);
  }
  .name {
    overflow: hidden;
    white-space: nowrap;
    text-overflow: ellipsis;
  }
  .name small {
    color: var(--fg-4);
    margin-right: 2px;
  }
  .kind {
    font-size: 11px;
    text-align: center;
    border: 1px solid var(--line);
    color: var(--fg-3);
  }
  .kind[data-k='法术'] {
    color: var(--tier-4);
  }
  .kind[data-k='治疗'] {
    color: var(--mint);
  }
  .bar {
    display: flex;
    height: 8px;
    background: var(--bg-2);
    overflow: hidden;
  }
  .bar i,
  .legend i {
    display: block;
    height: 100%;
  }
  .base {
    background: var(--fg-3);
  }
  .lineup {
    background: var(--tier-4);
  }
  .equip {
    background: var(--gold);
  }
  .num {
    text-align: right;
    font-variant-numeric: tabular-nums;
    color: var(--fg-1);
  }
  .legend {
    display: flex;
    align-items: center;
    gap: 10px;
    font-size: 11px;
    color: var(--fg-4);
  }
  .legend span {
    display: flex;
    align-items: center;
    gap: 4px;
  }
  .legend i {
    width: 8px;
    height: 8px;
  }
  .how {
    margin-left: auto;
    font-size: 11px;
    color: var(--fg-3);
  }
  .how:hover {
    color: var(--fg-1);
  }
  .notes li {
    display: block;
    font-size: 11px;
    color: var(--fg-4);
  }
  .notes li::before {
    content: '· ';
  }
</style>
