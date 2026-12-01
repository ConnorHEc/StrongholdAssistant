// 2026-11-30 增补：场上干员 DPS 的共用状态（对局页的干员列表用）；见 NOTICE。
// 宿主在场上、对局、我的干员变化时重算并推送 dps；参照敌人的选择记在本地
import { api } from './api'
import type { DpsResult, FieldCell, OperatorDps } from './api'

const LS = 'sa_dps'
const saved = (() => {
  try {
    return JSON.parse(localStorage.getItem(LS) ?? '{}') as { target?: string }
  } catch {
    return {}
  }
})()

export const DPS_SHORT: Record<string, string> = { round: '本回合敌人', dummy: '木桩', armored: '高防', resistant: '高法抗' }

class DpsStore {
  data = $state<DpsResult | null>(null)
  target = $state(saved.target ?? 'round')

  /** 选中的参照敌人在 targets 里的位置；没有「本回合」（回合未知）时退到第一个 */
  index = $derived(Math.max(0, (this.data?.targets ?? []).findIndex((t) => t.id === this.target)))
  /** 场上非治疗位的总 DPS */
  total = $derived(
    (this.data?.operators ?? []).filter((o) => o.damage !== '治疗').reduce((s, o) => s + (o.vs[this.index]?.total ?? 0), 0),
  )

  constructor() {
    // 旧宿主没有 dps 接口：当作没有
    api.dps?.().then((d) => (this.data = d), () => {})
    api.onDps?.((d) => (this.data = d))
  }

  setTarget(id: string) {
    this.target = id
    try {
      localStorage.setItem(LS, JSON.stringify({ target: id }))
    } catch {}
  }

  /** 这一格的干员本人（不含召唤物） */
  of(cell: FieldCell): OperatorDps | undefined {
    return this.data?.operators.find((o) => !o.owner && o.cell.zone === cell.zone && o.cell.col === cell.col && o.cell.row === cell.row)
  }

  /** 这一格干员的召唤物 */
  summonsOf(cell: FieldCell): OperatorDps[] {
    return this.data?.operators.filter((o) => !!o.owner && o.cell.zone === cell.zone && o.cell.col === cell.col && o.cell.row === cell.row) ?? []
  }
}

export const dps = new DpsStore()

export const fmtDps = (n: number) => (Math.abs(n) >= 10000 ? `${(n / 1000).toFixed(1)}k` : `${Math.round(n)}`)
