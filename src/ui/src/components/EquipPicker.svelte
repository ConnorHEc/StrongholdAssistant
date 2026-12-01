<script lang="ts">
  // 2026-11-30 增补：手动配装备的选择器。按阶筛选 + 搜索 + 图标网格，点一下就选上；见 NOTICE。
  import { app } from '../lib/state.svelte'
  import { asset, ROMAN } from '../lib/assets'
  import { opMatches } from '../lib/opsearch'
  import Icon from './Icon.svelte'

  interface Props {
    onpick: (name: string) => void
    onclose: () => void
  }
  let { onpick, onclose }: Props = $props()

  let tier = $state<number | null>(null)
  let q = $state('')
  const list = $derived(
    app.catalog.equipment
      .filter((e) => (tier === null || e.tier === tier) && opMatches(e.name, q))
      .sort((a, b) => a.tier - b.tier),
  )
  let input = $state<HTMLInputElement>()
  $effect(() => input?.focus())
</script>

<div class="ep">
  <div class="bar">
    <label class="sr">
      <Icon name="search" size={12} />
      <input bind:this={input} placeholder="搜装备" bind:value={q} onkeydown={(e) => e.key === 'Escape' && onclose()} />
    </label>
    <button class="x" onclick={onclose} aria-label="关闭"><Icon name="close" size={13} /></button>
  </div>
  <div class="tiers">
    <button class:on={tier === null} onclick={() => (tier = null)}>全部</button>
    {#each [1, 2, 3, 4, 5, 6] as t (t)}
      <button class:on={tier === t} onclick={() => (tier = tier === t ? null : t)} style:--c="var(--tier-{t})">{ROMAN[t]}</button>
    {/each}
  </div>
  <div class="grid">
    {#each list as e (e.name)}
      <button class="it" title="{e.name}（{ROMAN[e.tier]} 阶）\n{e.normal}" onclick={() => onpick(e.name)} style:--c="var(--tier-{e.tier})">
        <img src={asset.equipment(e.name)} alt="" loading="lazy" />
        <span>{e.name}</span>
      </button>
    {:else}
      <p class="empty">没有叫这个的装备</p>
    {/each}
  </div>
</div>

<style>
  .ep {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 6px;
    background: var(--bg-2);
    border: 1px solid var(--line);
  }
  .bar {
    display: flex;
    gap: 6px;
  }
  .sr {
    flex: 1;
    display: flex;
    align-items: center;
    gap: 5px;
    padding: 0 6px;
    height: 26px;
    background: var(--bg-1);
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
  .x {
    color: var(--fg-3);
  }
  .x:hover {
    color: var(--fg-1);
  }
  .tiers {
    display: flex;
    gap: 3px;
  }
  .tiers button {
    flex: 1;
    height: 22px;
    font-size: var(--fs-xs);
    color: var(--c, var(--fg-3));
    border: 1px solid var(--line);
  }
  .tiers button.on {
    background: var(--bg-4);
    border-color: var(--c, var(--line-hi));
  }
  .grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(58px, 1fr));
    gap: 4px;
    max-height: 220px;
    overflow-y: auto;
  }
  .it {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 2px;
    padding: 4px 2px;
    border: 1px solid transparent;
    border-bottom-color: var(--c);
    background: var(--bg-1);
  }
  .it:hover {
    border-color: var(--c);
  }
  .it img {
    width: 34px;
    height: 34px;
  }
  .it span {
    width: 100%;
    font-size: 10px;
    line-height: 1.2;
    text-align: center;
    color: var(--fg-2);
    overflow: hidden;
    white-space: nowrap;
    text-overflow: ellipsis;
  }
  .empty {
    grid-column: 1 / -1;
    margin: 6px 0;
    font-size: var(--fs-sm);
    color: var(--fg-4);
  }
</style>
