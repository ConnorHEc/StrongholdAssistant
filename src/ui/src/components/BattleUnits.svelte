<script lang="ts">
  // 2026-11-30 增补：对局页的场上干员列表。一人一行：头像、精锐、装备、DPS；
  // 点行（或棋盘上的棋子）就地展开：改是谁、标精锐、配装备，改完 DPS 跟着刷新，不用切页面；见 NOTICE。
  import { slide } from 'svelte/transition'
  import { cubicOut } from 'svelte/easing'
  import { app } from '../lib/state.svelte'
  import { field, cellKey } from '../lib/field.svelte'
  import { dps, fmtDps, DPS_SHORT } from '../lib/dps.svelte'
  import { asset, ROMAN } from '../lib/assets'
  import { opMatches } from '../lib/opsearch'
  import type { FieldUnit } from '../lib/api'
  import SectionHeader from './SectionHeader.svelte'
  import Select from './Select.svelte'
  import EquipPicker from './EquipPicker.svelte'
  import Icon from './Icon.svelte'
  import { api } from '../lib/api'

  interface Props {
    /** 展开的那格（cellKey）；和棋盘上的选中同步 */
    selected: string | null
    onselect: (key: string | null) => void
  }
  let { selected, onselect }: Props = $props()

  const LS = 'sa_battleunits'
  let folded = $state(localStorage.getItem(LS) === 'folded')
  $effect(() => {
    try {
      localStorage.setItem(LS, folded ? 'folded' : 'open')
    } catch {}
  })

  // 按站位排（不按 DPS 排），改装备时行不会跳来跳去
  const order = (a: FieldUnit, b: FieldUnit) => a.row - b.row || a.col - b.col
  const board = $derived(field.units.filter((u) => u.zone === 'board').sort(order))
  const bench = $derived(field.units.filter((u) => u.zone === 'bench' && u.operator).sort(order))
  const max = $derived(Math.max(1, ...board.map((u) => dps.of(u)?.vs[dps.index]?.total ?? 0)))
  const targets = $derived((dps.data?.targets ?? []).map((t) => ({ value: t.id, label: DPS_SHORT[t.id] ?? t.label })))
  const targetLabel = $derived(dps.data?.targets[dps.index]?.label ?? '')
  let notes = $state(false)

  // ── 编辑：是谁、精锐、装备
  let renaming = $state(false)
  let q = $state('')
  let picking = $state<number | null>(null)
  $effect(() => {
    selected
    renaming = false
    picking = null
    q = ''
  })

  async function run(f: () => Promise<void>) {
    try {
      await f()
    } catch (e) {
      app.showToast((e as Error).message, true)
    }
  }
  // ── 盟约层数：看这次用了多少层；没读到的点一下手动填
  const layers = $derived(dps.data?.layers ?? [])
  const missing = $derived(layers.filter((l) => l.active && l.source === 'none'))
  let editing = $state<string | null>(null)
  let draft = $state('')
  function editLayer(id: string, now: number) {
    editing = editing === id ? null : id
    draft = now ? String(now) : ''
  }
  function saveLayer(id: string, value: number | null) {
    editing = null
    run(() => api.setCovenantLayers(id, value))
  }
  const SOURCE: Record<string, string> = { read: '读到', manual: '手填', none: '没读到' }

  const slots = (u: FieldUnit) => (u.operator ? app.op(u.operator)?.equipSlots?.[u.elite ? 'elite' : 'normal'] ?? 2 : 2)
  const gear = (u: FieldUnit) => u.equipment ?? []
  const hasElite = (name: string) => !!app.eq(name)?.elite
  const setGear = (u: FieldUnit, list: { name: string; elite: boolean | null }[]) => run(() => field.setEquipment(u, list))
  const choices = (u: FieldUnit) =>
    u.candidates.length ? u.candidates.map((c) => c.operator) : u.operator ? [u.operator] : []
  const tierAll = (u: FieldUnit) => app.catalog.operators.filter((o) => o.tier === u.tier && opMatches(o.name, q)).map((o) => o.name)
</script>

<section class="bu">
  <SectionHeader title="场上干员" en="OPERATORS" tag={`DPS 合计 ${fmtDps(dps.total)}`} ontoggle={() => (folded = !folded)} {folded}>
    {#snippet right()}
      {#if targets.length > 1}
        <span class="tsel" title={targetLabel}>
          <Select value={dps.data?.targets[dps.index]?.id ?? dps.target} options={targets} onchange={(v) => dps.setTarget(v)} width={84} label="参照敌人" />
        </span>
      {/if}
    {/snippet}
  </SectionHeader>
  {#if !folded}
    <div class="body" transition:slide={{ duration: 180, easing: cubicOut }}>
      {#if layers.length}
        <div class="lay">
          <span class="lyh">盟约层数{#if missing.length}<em>{missing.length} 个激活的没读到，按 0 算，点一下手动填</em>{/if}</span>
          <div class="chips">
            {#each layers as l (l.id)}
              <button class="lchip" class:off={!l.active} class:none={l.active && l.source === 'none'} class:open={editing === l.id}
                title="{l.name}：场上 {l.count} 人{l.activateAt ? `，${l.activateAt} 人激活` : ''}{l.active ? '' : '（没激活，层数不生效）'}。层数{SOURCE[l.source]}，点一下手动改"
                onclick={() => editLayer(l.id, l.layers)}>
                <i class="glyph" style:--src="url({asset.bond(l.id)})"></i>{l.name}<b>{l.layers}</b><small data-s={l.source}>{SOURCE[l.source]}</small>
              </button>
            {/each}
          </div>
          {#if editing}
            {@const l = layers.find((x) => x.id === editing)}
            {#if l}
              <form class="ledit" onsubmit={(e) => { e.preventDefault(); const n = parseInt(draft, 10); if (!Number.isNaN(n)) saveLayer(l.id, Math.max(0, n)) }} transition:slide={{ duration: 140 }}>
                <span>{l.name} 层数</span>
                <!-- svelte-ignore a11y_autofocus -->
                <input type="number" min="0" max="9999" bind:value={draft} autofocus placeholder="游戏里显示的层数" />
                <button type="submit" class="ok">确定</button>
                {#if l.source === 'manual'}<button type="button" onclick={() => saveLayer(l.id, null)}>清掉手填</button>{/if}
                <button type="button" onclick={() => (editing = null)}>取消</button>
              </form>
            {/if}
          {/if}
        </div>
      {/if}
      {#if board.length === 0}
        <p class="empty">还没认出场上的人。到休整期点「识别」，或在上面的棋盘里点空格子加人。</p>
      {/if}
      {#each board as u (cellKey(u))}
        {@render row(u)}
      {/each}
      {#if bench.length}
        <div class="sub">整备区 {bench.length} 人<small>不上场不算 DPS，也能先配装备</small></div>
        {#each bench as u (cellKey(u))}
          {@render row(u)}
        {/each}
      {/if}
      {#if dps.data}
        <div class="foot">
          <span class="target">{targetLabel}</span>
          <button class="how" onclick={() => (notes = !notes)}>{notes ? '收起' : '怎么算的'}</button>
        </div>
        {#if notes}
          <ul class="notes" transition:slide={{ duration: 150 }}>
            {#each dps.data.assumptions as a}<li>{a}</li>{/each}
          </ul>
        {/if}
      {/if}
    </div>
  {/if}
</section>

{#snippet row(u: FieldUnit)}
  {@const key = cellKey(u)}
  {@const d = dps.of(u)}
  {@const v = d?.vs[dps.index]}
  {@const open = selected === key}
  <div class="row" class:open data-unit={key}>
    <button class="line" onclick={() => onselect(open ? null : key)} aria-expanded={open}>
      <span class="av" style:--c="var(--tier-{u.tier})">
        {#if u.operator}<img src={asset.operator(u.operator)} alt="" />{:else}<b>?</b>{/if}
        {#if u.elite}<em class="el">精</em>{/if}
      </span>
      <span class="nm">
        <b>{u.operator ?? '不知道是谁'}</b>
        <small
          >{ROMAN[u.tier]}{#if u.status === 'pending'}<i class="warn">待确认</i>{/if}{#if d?.damage}<i class="k" data-k={d.damage}>{d.damage}</i>{/if}</small
        >
      </span>
      <span class="gear">
        {#each gear(u) as e, i (e.name + i)}
          <img src={asset.equipment(e.name)} alt={e.name} title="{e.name}{e.elite ? '（进阶）' : ''}" class:adv={e.elite} />
        {/each}
      </span>
      {#if u.zone === 'board'}
        <span class="dps">
          <b>{v ? fmtDps(v.total) : '—'}</b>
          <i class="bar"><i style:width="{v ? (v.total / max) * 100 : 0}%"></i></i>
        </span>
      {/if}
      <span class="chev"><Icon name="arrowDown" size={14} /></span>
    </button>
    {#if open}
      <div class="edit" transition:slide={{ duration: 160, easing: cubicOut }}>
        <!-- 是谁 -->
        <div class="fld">
          <span class="lb">是谁</span>
          <div class="who">
            {#if !renaming}
              {#each choices(u) as name, i (name)}
                <button class="chip" class:cur={name === u.operator} onclick={() => run(() => field.confirm(u, name))}>
                  <img src={asset.operator(name)} alt="" />{name}{#if u.candidates.length && i === 0 && name !== u.operator}<em>最像</em>{/if}
                </button>
              {/each}
              <button class="chip ghost" onclick={() => (renaming = true)}><Icon name="search" size={11} />改成别人</button>
            {:else}
              <label class="sr"><Icon name="search" size={12} /><input placeholder="搜 {ROMAN[u.tier]} 阶干员" bind:value={q} /></label>
              <div class="names">
                {#each tierAll(u) as name (name)}
                  <button class="chip" class:cur={name === u.operator} onclick={() => run(async () => { await field.confirm(u, name); renaming = false })}>
                    <img src={asset.operator(name)} alt="" loading="lazy" />{name}
                  </button>
                {:else}
                  <span class="hint">没有叫这个的 {ROMAN[u.tier]} 阶干员</span>
                {/each}
              </div>
              <button class="chip ghost" onclick={() => (renaming = false)}>取消</button>
            {/if}
          </div>
        </div>
        {#if u.operator}
          <!-- 精锐 -->
          <div class="fld">
            <span class="lb">形态</span>
            <div class="seg2">
              <button class:on={!u.elite} onclick={() => u.elite && run(() => field.setElite(u, false))}>普通</button>
              <button class:on={!!u.elite} class="gold" onclick={() => !u.elite && run(() => field.setElite(u, true))}>精锐<small>3 合 1</small></button>
            </div>
          </div>
          <!-- 装备 -->
          <div class="fld top">
            <span class="lb">装备</span>
            <div class="slots">
              {#each gear(u) as e, i (e.name + i)}
                <div class="slot">
                  <img src={asset.equipment(e.name)} alt="" />
                  <span class="en">{e.name}</span>
                  <span class="q">
                    <button class:on={!e.elite} onclick={() => setGear(u, gear(u).map((x, j) => (j === i ? { ...x, elite: false } : x)))}>普通</button>
                    <button class:on={!!e.elite} class="gold" disabled={!hasElite(e.name)} title={hasElite(e.name) ? '' : '这件没有进阶效果'}
                      onclick={() => setGear(u, gear(u).map((x, j) => (j === i ? { ...x, elite: true } : x)))}>进阶</button>
                  </span>
                  <button class="rm" aria-label="拿掉 {e.name}" onclick={() => setGear(u, gear(u).filter((_, j) => j !== i))}><Icon name="close" size={12} /></button>
                </div>
              {/each}
              {#if gear(u).length < slots(u)}
                {#if picking === null}
                  <button class="add" onclick={() => (picking = gear(u).length)}><Icon name="add" size={12} />加装备<small>{gear(u).length} / {slots(u)}</small></button>
                {:else}
                  <EquipPicker onclose={() => (picking = null)} onpick={(name) => { setGear(u, [...gear(u), { name, elite: false }]); picking = null }} />
                {/if}
              {/if}
              <span class="hint">手动配的；之后在游戏里选中这名干员读到装备，会以读到的为准</span>
            </div>
          </div>
        {/if}
        {#if d && v}
          <!-- DPS 构成 -->
          <div class="fld top">
            <span class="lb">DPS</span>
            <div class="break">
              <span class="parts">
                <i class="p base" style:flex={Math.max(0, v.base)}></i><i class="p lineup" style:flex={Math.max(0, v.lineup)}></i><i class="p equip" style:flex={Math.max(0, v.equipment)}></i>
              </span>
              <span class="nums">
                自身 <b>{fmtDps(v.base)}</b> · 盟约·光环 <b>{fmtDps(v.lineup)}</b> · 装备 <b>{fmtDps(v.equipment)}</b>{#if d.damage === '治疗'}（每秒治疗）{/if}
              </span>
              <span class="meta">攻击 {d.baseAtk} → {d.atk}（不含技能）· 每秒 {d.attacksPerSecond} 次{#if d.reach} · {d.reach}（按单体算）{/if}</span>
              {#each dps.summonsOf(u) as s (s.operator)}
                <span class="meta">↳ 召唤物 {s.operator}：{fmtDps(s.vs[dps.index]?.total ?? 0)}</span>
              {/each}
            </div>
          </div>
        {/if}
      </div>
    {/if}
  </div>
{/snippet}

<style>
  .body {
    display: flex;
    flex-direction: column;
    background: var(--bg-1);
    padding: 4px 6px 8px;
    gap: 2px;
  }
  .lay {
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 4px 2px 8px;
    margin-bottom: 4px;
    border-bottom: 1px solid var(--line-soft);
  }
  .lyh {
    font-size: var(--fs-xs);
    color: var(--fg-3);
  }
  .lyh em {
    margin-left: 6px;
    font-style: normal;
    color: var(--gold);
  }
  .chips {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }
  .lchip {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    height: 24px;
    padding: 0 6px 0 4px;
    font-size: var(--fs-xs);
    color: var(--fg-2);
    border: 1px solid var(--line);
    background: var(--bg-2);
  }
  .glyph {
    width: 14px;
    height: 14px;
    background: currentColor;
    mask: var(--src) center / contain no-repeat;
    -webkit-mask: var(--src) center / contain no-repeat;
  }
  .lchip b {
    color: var(--fg-1);
    font-variant-numeric: tabular-nums;
  }
  .lchip small {
    font-size: 10px;
    color: var(--fg-4);
  }
  .lchip small[data-s='manual'] {
    color: var(--tier-4);
  }
  .lchip.none {
    border-color: rgb(var(--gold-rgb) / 0.6);
  }
  .lchip.none small {
    color: var(--gold);
  }
  .lchip.off {
    opacity: 0.5;
  }
  .lchip.open,
  .lchip:hover {
    border-color: var(--fg-3);
    color: var(--fg-1);
  }
  .ledit {
    display: flex;
    align-items: center;
    gap: 6px;
    font-size: var(--fs-xs);
    color: var(--fg-3);
  }
  .ledit input {
    width: 90px;
    height: 24px;
    padding: 0 6px;
    background: var(--bg-2);
    border: 1px solid var(--line);
    color: var(--fg-1);
    font-size: var(--fs-sm);
  }
  .ledit button {
    height: 24px;
    padding: 0 8px;
    color: var(--fg-2);
    border: 1px solid var(--line);
  }
  .ledit button.ok {
    color: var(--mint);
    border-color: var(--mint-lo);
  }
  .empty,
  .hint {
    font-size: var(--fs-xs);
    color: var(--fg-4);
  }
  .empty {
    margin: 8px 4px;
  }
  .tsel {
    position: relative;
    z-index: 2;
    font-size: var(--fs-sm);
  }
  .sub {
    margin: 8px 2px 2px;
    font-size: var(--fs-sm);
    color: var(--fg-3);
  }
  .sub small {
    margin-left: 6px;
    color: var(--fg-4);
  }
  .row {
    border: 1px solid transparent;
  }
  .row.open {
    border-color: var(--line-strong);
    background: var(--bg-1a);
  }
  .line {
    width: 100%;
    display: grid;
    grid-template-columns: 34px minmax(0, 1fr) auto 72px 16px;
    align-items: center;
    gap: 7px;
    padding: 3px 4px;
    text-align: left;
  }
  .line:hover {
    background: var(--bg-2);
  }
  .av {
    position: relative;
    width: 34px;
    height: 34px;
    background: var(--bg-3);
    box-shadow: inset 0 -2px 0 var(--c);
    display: grid;
    place-items: center;
    overflow: hidden;
  }
  .av img {
    width: 100%;
    height: 100%;
    object-fit: cover;
  }
  .av b {
    color: var(--fg-3);
  }
  .el {
    position: absolute;
    top: 0;
    right: 0;
    padding: 0 2px;
    font-size: 10px;
    font-style: normal;
    line-height: 1.3;
    color: var(--gold-ink);
    background: var(--gold);
  }
  .nm {
    display: flex;
    flex-direction: column;
    min-width: 0;
  }
  .nm b {
    font-size: var(--fs-sm);
    color: var(--fg-1);
    overflow: hidden;
    white-space: nowrap;
    text-overflow: ellipsis;
  }
  .nm small {
    display: flex;
    gap: 5px;
    font-size: 11px;
    color: var(--fg-4);
  }
  .nm i {
    font-style: normal;
  }
  .warn {
    color: var(--gold);
  }
  .k[data-k='法术'] {
    color: var(--tier-4);
  }
  .k[data-k='治疗'] {
    color: var(--mint);
  }
  .k[data-k='物理'] {
    color: var(--fg-3);
  }
  .gear {
    display: flex;
    gap: 2px;
  }
  .gear img {
    width: 22px;
    height: 22px;
    background: var(--bg-3);
    border-bottom: 2px solid var(--fg-4);
  }
  .gear img.adv {
    border-bottom-color: var(--gold);
  }
  .dps {
    display: flex;
    flex-direction: column;
    align-items: flex-end;
    gap: 2px;
  }
  .dps b {
    font-size: var(--fs-sm);
    font-variant-numeric: tabular-nums;
    color: var(--fg-1);
  }
  .bar {
    display: block;
    width: 100%;
    height: 4px;
    background: var(--bg-3);
  }
  .bar i {
    display: block;
    height: 100%;
    background: var(--tier-4);
  }
  .chev {
    color: var(--fg-4);
    transition: transform var(--t-mid);
  }
  .row.open .chev {
    transform: rotate(180deg);
  }
  .edit {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 6px 8px 10px;
    border-top: 1px solid var(--line-soft);
  }
  .fld {
    display: grid;
    grid-template-columns: 32px minmax(0, 1fr);
    align-items: center;
    gap: 8px;
  }
  .fld.top {
    align-items: start;
  }
  .lb {
    font-size: var(--fs-xs);
    color: var(--fg-4);
    padding-top: 2px;
  }
  .who,
  .names {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }
  .names {
    width: 100%;
    max-height: 150px;
    overflow-y: auto;
  }
  .chip {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    height: 26px;
    padding: 0 7px 0 2px;
    font-size: var(--fs-xs);
    color: var(--fg-2);
    border: 1px solid var(--line);
    background: var(--bg-2);
  }
  .chip img {
    width: 22px;
    height: 22px;
  }
  .chip em {
    font-style: normal;
    color: var(--gold);
  }
  .chip.cur {
    border-color: var(--mint);
    color: var(--fg-1);
  }
  .chip.ghost {
    padding-left: 7px;
    color: var(--fg-3);
    background: none;
  }
  .chip:hover {
    color: var(--fg-1);
  }
  .sr {
    display: flex;
    align-items: center;
    gap: 5px;
    width: 100%;
    height: 26px;
    padding: 0 6px;
    background: var(--bg-2);
    border: 1px solid var(--line);
    color: var(--fg-3);
  }
  .sr input {
    flex: 1;
    min-width: 0;
    background: none;
    border: none;
    outline: none;
    color: var(--fg-1);
    font-size: var(--fs-sm);
  }
  .seg2,
  .q {
    display: inline-flex;
    border: 1px solid var(--line);
    width: fit-content;
  }
  .seg2 button,
  .q button {
    padding: 2px 10px;
    font-size: var(--fs-xs);
    color: var(--fg-3);
  }
  .q button {
    padding: 1px 6px;
  }
  .seg2 button small {
    margin-left: 4px;
    font-size: 10px;
    color: var(--fg-4);
  }
  .seg2 button.on,
  .q button.on {
    background: var(--bg-4);
    color: var(--fg-1);
  }
  .seg2 button.gold.on,
  .q button.gold.on {
    background: rgb(var(--gold-rgb) / 0.18);
    color: var(--gold);
  }
  .q button:disabled {
    opacity: 0.35;
  }
  .slots {
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .slot {
    display: grid;
    grid-template-columns: 26px minmax(0, 1fr) auto 18px;
    align-items: center;
    gap: 6px;
    padding: 2px 4px 2px 2px;
    background: var(--bg-2);
  }
  .slot img {
    width: 26px;
    height: 26px;
  }
  .en {
    font-size: var(--fs-xs);
    color: var(--fg-1);
    overflow: hidden;
    white-space: nowrap;
    text-overflow: ellipsis;
  }
  .rm {
    color: var(--fg-4);
  }
  .rm:hover {
    color: var(--red-fg);
  }
  .add {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    width: fit-content;
    height: 26px;
    padding: 0 8px;
    font-size: var(--fs-xs);
    color: var(--fg-2);
    border: 1px dashed var(--line-hi);
  }
  .add small {
    color: var(--fg-4);
  }
  .add:hover {
    color: var(--fg-1);
    border-color: var(--fg-3);
  }
  .break {
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  .parts {
    display: flex;
    height: 6px;
    background: var(--bg-3);
  }
  .p.base {
    background: var(--fg-3);
  }
  .p.lineup {
    background: var(--tier-4);
  }
  .p.equip {
    background: var(--gold);
  }
  .nums {
    font-size: var(--fs-xs);
    color: var(--fg-3);
  }
  .nums b {
    color: var(--fg-1);
    font-variant-numeric: tabular-nums;
  }
  .meta {
    font-size: 11px;
    color: var(--fg-4);
  }
  .foot {
    display: flex;
    align-items: center;
    margin-top: 6px;
    font-size: 11px;
    color: var(--fg-4);
  }
  .how {
    margin-left: auto;
    font-size: 11px;
    color: var(--fg-3);
  }
  .how:hover {
    color: var(--fg-1);
  }
  .notes {
    list-style: none;
    margin: 2px 0 0;
    padding: 0;
  }
  .notes li {
    font-size: 11px;
    color: var(--fg-4);
  }
  .notes li::before {
    content: '· ';
  }
</style>
