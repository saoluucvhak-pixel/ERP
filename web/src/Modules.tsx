import { type AppModule, type FlowNode } from './appmodules'
import { navStore } from './nav'
import { hasPermission } from './perms'
import { canOpenScreen } from './screenaccess'

/** Tab "Quy trình": các nghiệp vụ nối nhau trên một trục, xen kẽ trên và dưới (như mẫu), báo cáo bên phải, lối tắt danh mục bên dưới. Phân hệ có nhiều luồng thì mỗi luồng một hàng. */
export function FlowTab({ module, labels, counts }: { module: AppModule; labels: Record<string, string>; counts: Record<string, number> }) {
  const go = (screen: string) => navStore.go?.(screen)
  // Chỉ vẽ nghiệp vụ, báo cáo và danh mục mà người dùng mở được.
  const can = (x: { screen: string }) => canOpenScreen(x.screen, hasPermission)
  const m = { ...module, flow: module.flow.filter(can), reports: module.reports.filter(can), catalogs: module.catalogs.filter(can) }
  const n = m.flow.length, lanes = [...new Set(m.flow.map(x => x.lane).filter(x => x !== undefined))]
  const open = (node: FlowNode) => (node.tab ? navStore.go?.(node.screen, undefined, { tab: node.tab }) : go(node.screen))
  return (
    <div className="flow-tab">
      <div className="flow-main">
        <div className="flow-card">
          <div className="flow-title">{m.title}</div>
          {lanes.length > 0 ? lanes.map(lane => (
            <section key={lane} className="flow-lane" aria-label={lane}>
              <h3>{lane}</h3>
              <div>{m.flow.filter(x => x.lane === lane).map(node => (
                <button key={node.label} className="flow-node" onClick={() => open(node)} title={labels[node.screen]}>
                  <span className="flow-icon" aria-hidden>{node.icon}</span><span className="flow-label">{node.label}</span></button>))}</div>
            </section>))
          : <div className="flow-diagram" style={{ gridTemplateColumns: `repeat(${n}, minmax(0, 1fr))` }}>
            <div className="flow-line" style={{ gridColumn: `1 / ${n + 1}` }} />
            {m.flow.map((node, i) => (
              <button key={i} className={`flow-node ${i % 2 === 0 ? 'up' : 'down'}`} style={{ gridColumn: i + 1, gridRow: i % 2 === 0 ? 1 : 3 }} onClick={() => open(node)} title={labels[node.screen]}>
                <span className="flow-icon" aria-hidden>{node.icon}</span>
                <span className="flow-label">{node.label}</span>
              </button>))}
          </div>}
        </div>
        <div className="flow-card flow-report">
          <div className="flow-title">BÁO CÁO</div>
          <ul>{m.reports.map(r => <li key={r.label}><button className="link" onClick={() => go(r.screen)}>{r.label}</button></li>)}</ul>
        </div>
      </div>
      {m.catalogs.length > 0 && <div className="flow-catalogs">{m.catalogs.map(c => <button key={c.label} className="link" onClick={() => navStore.go?.(c.screen, undefined, c.tab ? { setupTab: c.tab } : undefined)}>{c.label}</button>)}</div>}
      {Object.keys(counts).length > 0 && <div className="flow-hints">{Object.entries(counts).map(([k, v]) => <span key={k} className="muted">{labels[k]}: <b>{v}</b> việc đang chờ</span>)}</div>}
    </div>
  )
}
