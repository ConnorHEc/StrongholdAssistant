<script lang="ts">
  // 2026-11-30 增补：对局页。打一回合要看的放一页：经济、棋盘、场上干员（精锐 / 装备 / DPS 就地改）、
  // 本回合敌人、盟约状态。完整信息（禁用、可用阵容等）仍在「本局」页；见 NOTICE。
  import { tick } from 'svelte'
  import { slide } from 'svelte/transition'
  import { cubicOut } from 'svelte/easing'
  import { app } from '../lib/state.svelte'
  import { cellKey } from '../lib/field.svelte'
  import { asset } from '../lib/assets'
  import type { FieldUnit } from '../lib/api'
  import EconomyBar from '../components/EconomyBar.svelte'
  import FieldBoard from '../components/FieldBoard.svelte'
  import BattleUnits from '../components/BattleUnits.svelte'
  import RoundEnemyList from '../components/RoundEnemyList.svelte'
  import BondStatus from '../components/BondStatus.svelte'
  import SectionHeader from '../components/SectionHeader.svelte'

  let selected = $state<string | null>(null)
  // 点棋盘上的棋子：展开下面对应的干员行，并滚到能看见
  async function pickOnBoard(u: FieldUnit) {
    const key = cellKey(u)
    selected = selected === key ? null : key
    if (!selected) return
    await tick()
    document.querySelector(`[data-unit="${CSS.escape(key)}"]`)?.scrollIntoView({ block: 'nearest', behavior: 'smooth' })
  }

  const LS = 'sa_battle_enemy'
  let enemyOpen = $state(localStorage.getItem(LS) !== 'folded')
  $effect(() => {
    try {
      localStorage.setItem(LS, enemyOpen ? 'open' : 'folded')
    } catch {}
  })
</script>

<div class="battle">
  <EconomyBar compact />
  <FieldBoard onpick={pickOnBoard} {selected} />
  <BattleUnits {selected} onselect={(k) => (selected = k)} />
  <section>
    <SectionHeader title="本回合敌人" en="HOSTILE INTEL" ontoggle={() => (enemyOpen = !enemyOpen)} folded={!enemyOpen}>
      {#snippet icon()}
        <img src={asset.stage('img_title_icon_enemy')} alt="" class="ti" />
      {/snippet}
    </SectionHeader>
    {#if enemyOpen}
      <div transition:slide={{ duration: 180, easing: cubicOut }}>
        <RoundEnemyList />
      </div>
    {/if}
  </section>
  <BondStatus />
  {#if app.match.source === 'none'}
    <p class="tip">还没识别本局：在游戏里打开对局详情会自动识别；禁用干员、可用阵容等完整信息在「本局」页。</p>
  {/if}
</div>

<style>
  .battle {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
  .ti {
    width: 18px;
    height: 18px;
  }
  .tip {
    margin: 0 4px;
    font-size: var(--fs-xs);
    color: var(--fg-4);
  }
</style>
