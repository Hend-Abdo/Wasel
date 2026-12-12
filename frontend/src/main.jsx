import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { createRoot } from 'react-dom/client';
import {
  LayoutDashboard, Boxes, ClipboardList, Users, Wallet, BrainCircuit,
  Search, Bell, ChevronDown, ArrowUpRight, ArrowDownRight, AlertTriangle,
  TrendingUp, Package, Clock3, CircleHelp, Menu, X, Download, Filter,
  Sparkles, CheckCircle2, Warehouse, Truck, BarChart3, Upload, FileCheck2, AlertCircle
} from 'lucide-react';
import './styles.css';

// The API base URL. Override it with VITE_API_URL when the API is not on localhost.
const API = (import.meta.env && import.meta.env.VITE_API_URL) || 'http://localhost:5000';
// The demo dataset is one snapshot: 2026-09-30, with 92 days of sales behind it.
const AS_OF = '2026-09-30';
const DAYS = 92;

const nav = [
  {id:'overview',label:'Overview',icon:LayoutDashboard},
  {id:'inventory',label:'Inventory',icon:Boxes},
  {id:'orders',label:'Replenishment',icon:ClipboardList},
  {id:'slow',label:'Slow moving',icon:Clock3},
  {id:'excess',label:'Excess stock',icon:Package},
  {id:'import',label:'Import',icon:Upload},
];
const pageTitles = {...Object.fromEntries(nav.map(n=>[n.id,n.label])), insights:'Wasel AI Assistant'};

const nf = new Intl.NumberFormat('en-US');
const money = (v) => `EGP ${nf.format(Math.round(Number(v) || 0))}`;
const num = (v, digits = 0) => nf.format(digits ? Number(Number(v).toFixed(digits)) : Math.round(Number(v) || 0));

const RISK = {
  out:      { label: 'Out of stock', tone: 'danger' },
  critical: { label: 'Critical',     tone: 'danger' },
  high:     { label: 'High risk',    tone: 'warning' },
  medium:   { label: 'Watch',        tone: 'info' },
  ok:       { label: 'Healthy',      tone: 'good' },
  no_sales: { label: 'No recent sale', tone: 'info' },
};
const SLOW = {
  no_sales: { label: 'No sales',  tone: 'danger' },
  slow:     { label: 'Slow',      tone: 'warning' },
  watch:    { label: 'On watch',  tone: 'info' },
  moving:   { label: 'Moving',    tone: 'good' },
};
const EXCESS = {
  severe: { label: 'Severe', tone: 'danger' },
  excess: { label: 'Excess', tone: 'warning' },
};
const PRIORITY = {
  urgent: { label: 'Urgent', tone: 'danger' },
  soon:   { label: 'Soon',   tone: 'warning' },
  plan:   { label: 'Plan',   tone: 'info' },
};

/** Loads the read endpoints the dashboard needs, and keeps their loading and error state. */
function useDashboard() {
  const empty = { loading: true, error: null, health: null, risk: null, replenishment: null, slow: null, excess: null };
  const [state, setState] = useState(empty);

  const load = useCallback(async () => {
    setState(s => ({ ...s, loading: true, error: null }));
    try {
      const [health, risk, replenishment, slow, excess] = await Promise.all([
        fetch(`${API}/api/stock-health?asOf=${AS_OF}&days=${DAYS}`).then(r => r.ok ? r.json() : Promise.reject(new Error(`stock-health ${r.status}`))),
        fetch(`${API}/api/stockout-risk?asOf=${AS_OF}&days=${DAYS}&take=200`).then(r => r.ok ? r.json() : Promise.reject(new Error(`stockout-risk ${r.status}`))),
        fetch(`${API}/api/replenishment?asOf=${AS_OF}&days=${DAYS}&take=200`).then(r => r.ok ? r.json() : Promise.reject(new Error(`replenishment ${r.status}`))),
        fetch(`${API}/api/slow-moving?asOf=${AS_OF}&days=${DAYS}&take=200`).then(r => r.ok ? r.json() : Promise.reject(new Error(`slow-moving ${r.status}`))),
        fetch(`${API}/api/excess-stock?asOf=${AS_OF}&days=${DAYS}&take=200`).then(r => r.ok ? r.json() : Promise.reject(new Error(`excess-stock ${r.status}`))),
      ]);
      setState({ loading: false, error: null, health, risk, replenishment, slow, excess });
    } catch (error) {
      setState({ loading: false, error: error.message || String(error), health: null, risk: null, replenishment: null, slow: null, excess: null });
    }
  }, []);

  useEffect(() => { load(); }, [load]);
  return { ...state, reload: load };
}

function Sidebar({page,setPage,mobileOpen,setMobileOpen,alerts}){
  return <aside className={`sidebar ${mobileOpen?'open':''}`}>
    <div className="brand"><div className="brand-mark"><Boxes size={22}/></div><div><b>Wasel</b><small>WASEL INTELLIGENCE</small></div><button className="close-mobile" onClick={()=>setMobileOpen(false)}><X/></button></div>
    <div className="company-switch"><div className="company-avatar">E</div><div><b>Example Distribution Co.</b><small>Demo tenant</small></div><ChevronDown size={16}/></div>
    <div className="nav-label">Main menu</div>
    <nav>{nav.map(item=><button key={item.id} onClick={()=>{setPage(item.id);setMobileOpen(false)}} className={`nav-item ${page===item.id?'active':''}`}><item.icon size={18}/><span>{item.label}</span>{item.id==='inventory'&&alerts>0&&<i className="nav-count">{alerts}</i>}</button>)}</nav>
    <div className="nav-label second">AI insights</div>
    <button className={`nav-item ${page==='insights'?'active':''}`} onClick={()=>{setPage('insights');setMobileOpen(false)}}><BrainCircuit size={18}/><span>Wasel AI Assistant</span><span className="new-dot"/></button>
    <div className="sidebar-bottom"><div className="help-card"><div className="help-icon"><CircleHelp size={18}/></div><b>Need help?</b><p>Our team can help you manage your operations.</p><button onClick={()=>alert('The help center will be available in a later release.')}>Help center <ArrowUpRight size={14}/></button></div><div className="profile"><div className="profile-avatar">HA</div><div><b>Hend Abdo</b><small>MIS, Class of 2026</small></div><ChevronDown size={16}/></div></div>
  </aside>;
}
function Header({title,query,setQuery,showAlerts,setShowAlerts,setMobileOpen,alertCount,alerts}){
  return <header className="topbar"><div className="topbar-start"><button className="mobile-menu" onClick={()=>setMobileOpen(true)}><Menu/></button><div><div className="breadcrumb">Home <span>/</span> {title}</div><h1>{title}</h1></div></div><div className="top-actions"><div className="search-box"><Search size={17}/><input placeholder="Search items, warehouses..." value={query} onChange={e=>setQuery(e.target.value)}/><kbd>⌘ K</kbd></div><div className="alert-wrap"><button className="icon-btn" onClick={()=>setShowAlerts(!showAlerts)}><Bell size={19}/>{alertCount>0&&<i/>}</button>{showAlerts&&<div className="alert-pop"><b>Notifications</b>{(alerts||[]).map((a,i)=><p key={i}>{a}</p>)}</div>}</div><div className="top-avatar">H</div></div></header>;
}

function StatusBlock({loading, error, onRetry, children}){
  if (loading) return <div className="panel full-panel" style={{padding:'28px'}}>
    <div className="eyebrow"><span className="live-dot"/> Loading live figures from the database…</div>
    <p style={{color:'#64748b',marginTop:'8px'}}>Reading {API}/api/stock-health, /api/stockout-risk and /api/replenishment for {AS_OF}.</p>
  </div>;
  if (error) return <div className="panel full-panel" style={{padding:'28px'}}>
    <div className="eyebrow" style={{color:'#b91c1c'}}><AlertTriangle size={16}/> Could not read the API</div>
    <p style={{marginTop:'8px'}}>The dashboard could not reach <b>{API}</b> ({error}).</p>
    <p style={{color:'#64748b'}}>Start the API from <code>backend/Wasel.Api</code> with <code>dotnet run</code>, then reload.</p>
    <button className="primary-btn" style={{marginTop:'14px'}} onClick={onRetry}>Try again</button>
  </div>;
  return children;
}

function App(){
  const [page,setPage] = useState('overview');
  const [mobileOpen,setMobileOpen] = useState(false);
  const [query,setQuery] = useState('');
  const [showAlerts,setShowAlerts] = useState(false);
  const { loading, error, health, risk, replenishment, slow, excess, reload } = useDashboard();
  const title = pageTitles[page] || pageTitles.overview;

  const totals = useMemo(()=>{
    const warehouses = health?.warehouses || [];
    return {
      units: warehouses.reduce((s,w)=>s+Number(w.unitsOnHand||0),0),
      value: warehouses.reduce((s,w)=>s+Number(w.stockValue||0),0),
      belowMin: warehouses.reduce((s,w)=>s+Number(w.belowMinStock||0),0),
      noSales: warehouses.reduce((s,w)=>s+Number(w.noSalesInWindow||0),0),
      warehouses: warehouses.length,
    };
  },[health]);

  const counts = risk?.countsByRisk || {};
  const needReview = (counts.out||0) + (counts.critical||0) + (counts.high||0);

  const riskRows = useMemo(()=>{
    const rows = risk?.items || [];
    const q = query.trim().toLowerCase();
    return q ? rows.filter(r=>`${r.productName} ${r.sku} ${r.warehouseName} ${r.category||''}`.toLowerCase().includes(q)) : rows;
  },[risk,query]);

  const replRows = useMemo(()=>{
    const rows = replenishment?.items || [];
    const q = query.trim().toLowerCase();
    return q ? rows.filter(r=>`${r.productName} ${r.sku} ${r.warehouseName} ${r.supplierName||''}`.toLowerCase().includes(q)) : rows;
  },[replenishment,query]);

  const slowRows = useMemo(()=>{
    const rows = slow?.items || [];
    const q = query.trim().toLowerCase();
    return q ? rows.filter(r=>`${r.productName} ${r.sku} ${r.warehouseName} ${r.category||''}`.toLowerCase().includes(q)) : rows;
  },[slow,query]);

  const excessRows = useMemo(()=>{
    const rows = excess?.items || [];
    const q = query.trim().toLowerCase();
    return q ? rows.filter(r=>`${r.productName} ${r.sku} ${r.warehouseName} ${r.category||''}`.toLowerCase().includes(q)) : rows;
  },[excess,query]);

  const alerts = useMemo(()=>{
    if (loading) return [];
    if (error) return ['The dashboard cannot reach the API.'];
    const top = riskRows[0];
    const list = [`${num(needReview)} product/warehouse pairs need a stock review.`];
    if (top) list.push(`${top.productName} (${top.sku}) at ${top.warehouseName}: ${num(top.daysOfCover,1)} days of cover.`);
    if (replenishment) list.push(`${num(replenishment.itemsToOrder)} suggested order lines, ${money(replenishment.totalOrderValue)}.`);
    return list;
  },[loading,error,needReview,riskRows,replenishment]);

  // No trend arrows: this build has one snapshot, so an arrow would imply a comparison that does not exist.
  const Metric = ({label,value,sub,icon:Icon,note})=><div className="metric-card"><div className="metric-top"><span>{label}</span><div className="metric-icon"><Icon size={19}/></div></div><div className="metric-value">{value}</div><div className="metric-foot"><span className="change">{note}</span><span>{sub}</span></div></div>;

  const RiskTable = ({rows})=><div className="table-wrap"><table><thead><tr><th>Item</th><th>Warehouse</th><th>On hand</th><th>Days of cover</th><th>Lead time</th><th>Status</th></tr></thead><tbody>{rows.map(r=><tr key={`${r.warehouseCode}-${r.sku}`}><td><div className="product-cell"><div className="product-thumb"><Package size={17}/></div><div><b>{r.productName}</b><small>{r.sku} · {r.category || 'Uncategorised'}</small></div></div></td><td>{r.warehouseName}</td><td><b>{num(r.onHand)}</b> units</td><td>{num(r.daysOfCover,1)} d</td><td>{r.leadTimeDays} d</td><td><span className={`status ${(RISK[r.risk]||RISK.ok).tone}`}>{(RISK[r.risk]||RISK.ok).label}</span></td></tr>)}</tbody></table></div>;

  const ReplenTable = ({rows})=><div className="table-wrap"><table><thead><tr><th>Item</th><th>Warehouse</th><th>On hand</th><th>Order</th><th>Value</th><th>Priority</th></tr></thead><tbody>{rows.map(r=><tr key={`${r.warehouseCode}-${r.sku}`}><td><div className="product-cell"><div className="product-thumb"><Package size={17}/></div><div><b>{r.productName}</b><small>{r.sku} · {r.supplierName || 'No supplier recorded'}</small></div></div></td><td>{r.warehouseName}</td><td><b>{num(r.onHand)}</b> units</td><td><b>{num(r.recommendedQty)}</b> units</td><td><b>{money(r.orderValue)}</b></td><td><span className={`status ${(PRIORITY[r.priority]||PRIORITY.plan).tone}`}>{(PRIORITY[r.priority]||PRIORITY.plan).label}</span></td></tr>)}</tbody></table></div>;

  const SlowTable = ({rows})=><div className="table-wrap"><table><thead><tr><th>Item</th><th>Warehouse</th><th>On hand</th><th>Sold in {slow?.windowDays || DAYS} d</th><th>Days of cover</th><th>Last sale</th><th>Stock value</th><th>Status</th></tr></thead><tbody>{rows.map(r=><tr key={`${r.warehouseCode}-${r.sku}`}><td><div className="product-cell"><div className="product-thumb"><Package size={17}/></div><div><b>{r.productName}</b><small>{r.sku} · {r.category || 'Uncategorised'}</small></div></div></td><td>{r.warehouseName}</td><td><b>{num(r.onHand)}</b> units</td><td>{num(r.unitsSoldInWindow)} units</td><td>{r.daysOfCover === null ? '—' : `${num(r.daysOfCover,1)} d`}</td><td>{r.lastSaleDate ? `${r.daysSinceLastSale} d before snapshot` : 'Never in period'}</td><td><b>{money(r.stockValue)}</b></td><td><span className={`status ${(SLOW[r.status]||SLOW.watch).tone}`}>{(SLOW[r.status]||SLOW.watch).label}</span></td></tr>)}</tbody></table></div>;

  const ExcessTable = ({rows})=><div className="table-wrap"><table><thead><tr><th>Item</th><th>Warehouse</th><th>On hand</th><th>Daily sales</th><th>Days of cover</th><th>Excess units</th><th>Excess value</th><th>Status</th></tr></thead><tbody>{rows.map(r=><tr key={`${r.warehouseCode}-${r.sku}`}><td><div className="product-cell"><div className="product-thumb"><Package size={17}/></div><div><b>{r.productName}</b><small>{r.sku} · {r.category || 'Uncategorised'}</small></div></div></td><td>{r.warehouseName}</td><td><b>{num(r.onHand)}</b> units</td><td>{num(r.avgDailySales,2)} / day</td><td>{num(r.daysOfCover,1)} d</td><td><b>{num(r.excessUnits)}</b> units</td><td><b>{money(r.excessValue)}</b></td><td><span className={`status ${(EXCESS[r.status]||EXCESS.excess).tone}`}>{(EXCESS[r.status]||EXCESS.excess).label}</span></td></tr>)}</tbody></table></div>;

  const SlowMoving = ()=> <StatusBlock loading={loading} error={error} onRetry={reload}>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot"/> Live from PostgreSQL <span className="sample-tag">Snapshot {AS_OF}</span></div><h2>Slow-moving stock</h2><p>Stock that is not selling, and the money tied up in it. Slow means more than {slow?.slowCoverDays || 180} days of cover at the recent sales rate.</p></div></div>
    <div className="metrics-grid">
      <Metric label="No sale in window" value={num(slow?.countsByStatus?.no_sales || 0)} note={`${DAYS}-day window`} sub="pairs" icon={Clock3} kind="down"/>
      <Metric label="Slow" value={num(slow?.countsByStatus?.slow || 0)} note={`over ${slow?.slowCoverDays || 180} days cover`} sub="pairs" icon={Package} kind="down"/>
      <Metric label="On watch" value={num(slow?.countsByStatus?.watch || 0)} note="approaching the limit" sub="pairs" icon={AlertTriangle} kind="down"/>
      <Metric label="Capital tied up" value={money(slow?.valueInSlowItems || 0)} note="no-sale and slow pairs" sub="at cost" icon={Wallet}/>
    </div>
    <section className="panel full-panel"><div className="panel-head"><div><h3>What is not moving</h3><p>Largest holdings first. {num(slow?.pairsWithStock || 0)} pairs have stock on the snapshot date.</p></div><button className="primary-btn" onClick={reload}>Refresh</button></div><SlowTable rows={slowRows}/></section>
    <p className="rule-note">{slow?.rule || ''}</p>
  </StatusBlock>;

  const ExcessStock = ()=> <StatusBlock loading={loading} error={error} onRetry={reload}>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot"/> Live from PostgreSQL <span className="sample-tag">Snapshot {AS_OF}</span></div><h2>Excess stock</h2><p>Stock beyond what the sales rate justifies: the units above {excess?.targetCoverDays || 90} days of cover, and what they cost.</p></div></div>
    <div className="metrics-grid">
      <Metric label="Pairs over target" value={num(excess?.pairsOverTarget || 0)} note={`above ${excess?.targetCoverDays || 90} days cover`} sub="pairs" icon={Package} kind="down"/>
      <Metric label="Severe" value={num(excess?.countsByStatus?.severe || 0)} note="over 3x target cover" sub="pairs" icon={AlertTriangle} kind="down"/>
      <Metric label="Excess units" value={num(excess?.totalExcessUnits || 0)} note="beyond the sales rate" sub="units" icon={Boxes}/>
      <Metric label="Excess value" value={money(excess?.totalExcessValue || 0)} note="capital on the shelf" sub="at cost" icon={Wallet}/>
    </div>
    <section className="panel full-panel"><div className="panel-head"><div><h3>Where stock is piled up</h3><p>Largest excess value first. Pairs that sold nothing are in Slow moving.</p></div><button className="primary-btn" onClick={reload}>Refresh</button></div><ExcessTable rows={excessRows}/></section>
    <p className="rule-note">{excess?.rule || ''}</p>
  </StatusBlock>;

  const Overview = ()=> <StatusBlock loading={loading} error={error} onRetry={reload}>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot"/> Live from PostgreSQL <span className="sample-tag">Snapshot {AS_OF}</span></div><h2>Good morning, Hend</h2><p>Stock as of {AS_OF}, with sales from the last {DAYS} days.</p></div><div className="period-select"><BarChart3 size={16}/><span style={{padding:'6px 4px'}}>{health?.warehouses?.length || 0} warehouses</span></div></div>
    <div className="metrics-grid">
      <Metric label="Stock on hand" value={num(totals.units)} note={`${num(totals.warehouses)} warehouses`} sub="units" icon={Warehouse}/>
      <Metric label="Inventory value" value={money(totals.value)} note={`${num(totals.belowMin)} below minimum`} sub="at cost" icon={TrendingUp} kind="down"/>
      <Metric label="Stock at risk" value={num(needReview)} note={`${num(counts.out||0)} out of stock`} sub="pairs to review" icon={AlertTriangle} kind="down"/>
      <Metric label="Suggested orders" value={money(replenishment?.totalOrderValue||0)} note={`${num(replenishment?.itemsToOrder||0)} lines`} sub={`${num(replenishment?.totalUnits||0)} units`} icon={ClipboardList}/>
    </div>
    <div className="main-grid">
      <section className="panel inventory-panel"><div className="panel-head"><div><h3>Stock health</h3><p>Product and warehouse pairs closest to running out</p></div><button className="text-btn" onClick={()=>setPage('inventory')}>View all items <ArrowUpRight size={15}/></button></div><div className="stock-summary"><div><span className="dot danger-bg"/><b>{num((counts.out||0)+(counts.critical||0))}</b><small>Out or critical</small></div><div><span className="dot warning-bg"/><b>{num(counts.high||0)}</b><small>High risk</small></div><div><span className="dot info-bg"/><b>{num(counts.no_sales||0)}</b><small>No recent sale</small></div></div><RiskTable rows={riskRows.slice(0,4)}/></section>
      <section className="panel ai-panel"><div className="ai-heading"><div className="ai-symbol"><Sparkles size={19}/></div><div><h3>Wasel signals</h3><p>Read from the imported data</p></div><span className="ai-label">LIVE</span></div>
        <div className="insight critical"><div className="insight-icon"><AlertTriangle size={17}/></div><div><b>{riskRows[0] ? `${riskRows[0].productName} may run out` : 'No stockout risk found'}</b><p>{riskRows[0] ? `${riskRows[0].warehouseName} holds ${num(riskRows[0].onHand)} units, about ${num(riskRows[0].daysOfCover,1)} days at the recent sales rate, against a ${riskRows[0].leadTimeDays}-day lead time.` : 'Every stocked pair covers its lead time.'}</p><small>{riskRows[0] ? `${riskRows[0].sku} · ${(RISK[riskRows[0].risk]||RISK.ok).label}` : ''}</small></div></div>
        <div className="insight opportunity"><div className="insight-icon"><TrendingUp size={17}/></div><div><b>{replRows[0] ? `Order ${num(replRows[0].recommendedQty)} units of ${replRows[0].productName}` : 'Nothing to order'}</b><p>{replRows[0] ? `${replRows[0].warehouseName} would reach ${replenishment?.targetCoverDays || 30} days of cover; the line is worth ${money(replRows[0].orderValue)}.` : 'Stock covers the target cover days.'}</p><small>{replRows[0] ? `${replRows[0].sku} · ${(PRIORITY[replRows[0].priority]||PRIORITY.plan).label}` : ''}</small></div></div>
        <button className="ai-button" onClick={()=>setPage('insights')}>Explore insights <ArrowUpRight size={16}/></button><div className="ai-disclaimer">Figures are calculated by SQL from the imported snapshot and sales file. The assistant explains them; connect a model key for written analysis.</div></section>
    </div>
    <section className="panel orders-panel"><div className="panel-head"><div><h3>Replenishment suggestions</h3><p>What to order, how much, and what it costs</p></div><button className="text-btn" onClick={()=>setPage('orders')}>View all lines <ArrowUpRight size={15}/></button></div><ReplenTable rows={replRows.slice(0,3)}/><div style={{padding:'0 18px 16px',display:'flex',justifyContent:'flex-end'}}><a className="secondary-btn" href={`${API}/api/replenishment/export?asOf=${AS_OF}&days=${DAYS}&targetCoverDays=${replenishment?.targetCoverDays || 30}`} download>Download review CSV</a></div></section>
  </StatusBlock>;

  const Inventory = ()=> <StatusBlock loading={loading} error={error} onRetry={reload}>
    <section className="panel full-panel"><div className="panel-head"><div><h3>Items and stock</h3><p>Pairs that need a stock review</p></div><div style={{display:'flex',gap:'8px'}}><a className="secondary-btn" href={`${API}/api/stock-health/export?asOf=${AS_OF}&days=${DAYS}`} download>Download stock health CSV</a><button className="primary-btn" onClick={reload}>Refresh</button></div></div>
    <div className="filter-row"><div className="filter-chip"><Filter size={15}/> All warehouses <ChevronDown size={14}/></div><div className="filter-chip">All statuses <ChevronDown size={14}/></div><span className="results-count">{riskRows.length} pairs shown · {num(risk?.pairsWithStock)} stocked · {num(risk?.pairsWithSales)} with sales</span></div>
    <RiskTable rows={riskRows}/></section>
  </StatusBlock>;

  const Orders = ()=> <StatusBlock loading={loading} error={error} onRetry={reload}>
    <section className="panel full-panel"><div className="panel-head"><div><h3>Replenishment</h3><p>Suggested quantities at {replenishment?.targetCoverDays || 30} days of target cover. Review the CSV, then approve the order outside the app.</p></div><div style={{display:'flex',gap:'8px'}}><a className="secondary-btn" href={`${API}/api/replenishment/export?asOf=${AS_OF}&days=${DAYS}&targetCoverDays=${replenishment?.targetCoverDays || 30}`} download>Download review CSV</a><button className="primary-btn" onClick={reload}>Refresh</button></div></div>
    <div className="filter-row"><div className="filter-chip"><Filter size={15}/> All priorities <ChevronDown size={14}/></div><span className="results-count">{num(replenishment?.itemsToOrder)} lines · {num(replenishment?.totalUnits)} units · {money(replenishment?.totalOrderValue)}</span></div>
    <ReplenTable rows={replRows}/></section>
  </StatusBlock>;

  const Placeholder = ({kind})=><section className="panel empty-panel"><div className="empty-icon">{kind==='customers'?<Users/>:<Wallet/>}</div><h3>{kind==='customers'?'Customer management':'Track receivables'}</h3><p>This module is on the roadmap and will be built after the core inventory workflow is in place.</p><span className="status info">On the roadmap</span></section>;

  const ImportPage = ()=>{
    const [file,setFile] = useState(null);
    const [kind,setKind] = useState('stock');
    const [busy,setBusy] = useState(false);
    const [preview,setPreview] = useState(null);
    const [result,setResult] = useState(null);
    const [failure,setFailure] = useState(null);

    const send = async (path) => {
      if (!file) return;
      setBusy(true); setFailure(null); setResult(null);
      if (path.endsWith('/preview')) setPreview(null);
      try {
        const body = new FormData();
        body.append('file', file);
        const response = await fetch(`${API}/api/imports${path}?type=${kind}`, { method: 'POST', body });
        const data = await response.json();
        if (!response.ok) throw new Error(data.error || `HTTP ${response.status}`);
        if (path.endsWith('/preview')) setPreview(data);
        else { setResult(data); setPreview(null); reload(); }
      } catch (error) {
        setFailure(error.message || String(error));
      } finally {
        setBusy(false);
      }
    };

    const Report = ({report}) => <div style={{marginTop:'16px'}}>
      <div className="filter-row" style={{flexWrap:'wrap'}}>
        <span className="results-count">{report.totalRows} rows · {report.validRows} valid · {report.warningRows} warnings · {report.errorRows} errors</span>
        <span className={`status ${report.errorRows > 0 ? 'danger' : 'good'}`}>{report.batchStatus}</span>
      </div>
      {(report.issuesByCode || []).length > 0 && <div className="table-wrap"><table><thead><tr><th>Code</th><th>Severity</th><th>Rows</th></tr></thead><tbody>{report.issuesByCode.map(i=><tr key={i.code}><td><b>{i.code}</b></td><td>{i.severity}</td><td>{i.count}</td></tr>)}</tbody></table></div>}
      {(report.sampleErrors || []).length > 0 && <div style={{marginTop:'12px'}}><b style={{fontSize:'13px'}}>First problems</b>{report.sampleErrors.map((e,i)=><p key={i} style={{color:'#b91c1c',fontSize:'13px',margin:'4px 0'}}>{e}</p>)}</div>}
    </div>;

    return <section className="panel full-panel"><div className="panel-head"><div><h3>Import a stock or sales export</h3><p>Validate first, then import. The same validation the command line uses.</p></div></div>
      <div style={{padding:'0 18px 18px'}}>
        <div className="filter-row" style={{flexWrap:'wrap',gap:'10px'}}>
          <div className="filter-chip"><Filter size={15}/><select value={kind} onChange={e=>{setKind(e.target.value);setPreview(null);setResult(null)}} style={{border:'none',background:'transparent',font:'inherit'}}><option value="stock">Stock snapshot</option><option value="sales">Sales lines</option></select></div>
          <input type="file" accept=".csv,text/csv" onChange={e=>{setFile(e.target.files[0]||null);setPreview(null);setResult(null)}} style={{fontSize:'13px'}}/>
          <button className="primary-btn" disabled={!file||busy} onClick={()=>send('/preview')}>{busy?'Working…':'Validate file'}</button>
          {preview && <button className="secondary-btn" disabled={busy||preview.report.errorRows>0} onClick={()=>send('')}>Import now</button>}
        </div>
        {!file && <p style={{color:'#64748b',fontSize:'13px',marginTop:'12px'}}>Choose a CSV. Stock files are matched to existing SKUs and warehouses; sales files never create products.</p>}
        {failure && <div style={{marginTop:'14px',color:'#b91c1c'}}><AlertCircle size={16}/> {failure}</div>}
        {preview && <div style={{marginTop:'14px'}}><div className="eyebrow"><FileCheck2 size={15}/> Validation only, nothing written</div><Report report={preview.report}/></div>}
        {result && <div style={{marginTop:'14px'}}><div className="eyebrow"><CheckCircle2 size={15}/> {result.written ? 'Imported' : 'Not imported'}</div><Report report={result.report}/></div>}
      </div>
    </section>;
  };

  // The assistant page is a workspace, not a chat window: the question on the left, the figures the
  // tool returned underneath it, and the list of what it can answer on the right.
  const TOOL_CATALOGUE = [
    { tool:'stockout_risk', title:'Stockout risk', table:'StockSnapshot + SalesRecord',
      ask:'Which products will run out first?' },
    { tool:'replenishment', title:'Replenishment', table:'ReplenishmentQuery',
      ask:'What should I order this week?' },
    { tool:'slow_moving', title:'Slow moving', table:'SlowMovingQuery',
      ask:'Which products are slow moving?' },
    { tool:'excess_stock', title:'Excess stock', table:'ExcessStockQuery',
      ask:'Where do we hold excess stock?' },
    { tool:'stock_health', title:'Stock health', table:'StockHealthQuery',
      ask:'What is the stock value on hand?' },
  ];

  const Assistant = ()=>{
    const [question,setQuestion] = useState('');
    const [asked,setAsked] = useState(null);
    const [answer,setAnswer] = useState(null);
    const [busy,setBusy] = useState(false);
    const [failure,setFailure] = useState(null);

    const ask = async (text) => {
      const q = (text ?? question).trim();
      if (!q) return;
      setBusy(true); setFailure(null); setAsked(q); setAnswer(null);
      try {
        const response = await fetch(`${API}/api/assistant/ask?asOf=${AS_OF}&days=${DAYS}&targetCoverDays=30`, {
          method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ question: q })
        });
        const data = await response.json();
        if (!response.ok) throw new Error(data.error || `HTTP ${response.status}`);
        setAnswer(data);
      } catch (error) {
        setFailure(error.message || String(error));
        setAnswer(null);
      } finally {
        setBusy(false);
      }
    };

    const rows = Array.isArray(answer?.data) ? answer.data : [];
    const columns = rows.length ? Object.keys(rows[0]).slice(0, 5) : [];
    const cell = (v) => v === null || v === undefined ? '—'
      : typeof v === 'number' ? num(v, Number.isInteger(v) ? 0 : 2) : String(v);

    return <>
      <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot"/> Reads the database on every question <span className="sample-tag">Snapshot {AS_OF}</span></div><h2>Ask the data</h2><p>Every figure below is the result of a query the backend ran. The assistant picks the query and explains what came back.</p></div></div>
      <div className="assistant-grid">
        <div>
          <section className="panel">
            <div className="panel-head"><div><h3>Your question</h3><p>Plain language. It maps to one of five queries.</p></div></div>
            <div className="ask-row">
              <input value={question} onChange={e=>setQuestion(e.target.value)} onKeyDown={e=>{if(e.key==='Enter')ask()}}
                     placeholder="For example: which products are slow moving?" className="ask-input"/>
              <button className="primary-btn" disabled={busy||!question.trim()} onClick={()=>ask()}>{busy?'Running…':'Ask'}</button>
            </div>
            {failure && <p className="ask-error"><AlertCircle size={15}/> {failure}</p>}
            {!answer && !asked && !failure && <p className="ask-hint">Pick one of the five queries on the right to see it work.</p>}
          </section>

          {answer && <section className="panel answer-panel">
            <div className="panel-head"><div><h3>{asked}</h3><p>Answered by <b>{answer.tool}</b> · {answer.model && answer.model.startsWith('none') ? 'rules engine, no model key' : answer.model}</p></div><span className="status info">{answer.tool}</span></div>
            <p className="answer-text">{answer.answer}</p>
            <div className="answer-facts">
              <h4>Figures the query returned</h4>
              <ul>{answer.facts.map((f,i)=><li key={i}>{f}</li>)}</ul>
            </div>
            {columns.length > 0 && <div className="table-wrap"><table><thead><tr>{columns.map(c=><th key={c}>{c.replace(/([A-Z])/g,' $1')}</th>)}</tr></thead><tbody>
              {rows.slice(0,6).map((r,i)=><tr key={i}>{columns.map(c=><td key={c}>{cell(r[c])}</td>)}</tr>)}
            </tbody></table></div>}
            <p className="answer-source">Source: {answer.source}. No model is connected in this build, so the tool is chosen by rules; with a key, the model chooses the tool and the numbers still come from it.</p>
          </section>}
        </div>

        <aside className="panel tools-panel">
          <div className="panel-head"><div><h3>What it can answer</h3><p>Five queries, the same ones the dashboard uses</p></div></div>
          <ul className="tool-list">
            {TOOL_CATALOGUE.map(t=><li key={t.tool}>
              <button className="tool-item" onClick={()=>{setQuestion(t.ask);ask(t.ask)}}>
                <span className="tool-title">{t.title}</span>
                <span className="tool-ask">{t.ask}</span>
                <span className="tool-source">{t.table}</span>
              </button>
            </li>)}
          </ul>
          <p className="answer-source">No model key is configured in this build. The assistant still answers, choosing the query by rules; add WASEL_LLM_API_KEY to let a model choose instead.</p>
        </aside>
      </div>
    </>;
  };

  return <div className="app-shell"><Sidebar page={page} setPage={setPage} mobileOpen={mobileOpen} setMobileOpen={setMobileOpen} alerts={needReview}/>{mobileOpen&&<div className="scrim" onClick={()=>setMobileOpen(false)}/>}<main className="main-content"><Header title={title} query={query} setQuery={setQuery} showAlerts={showAlerts} setShowAlerts={setShowAlerts} setMobileOpen={setMobileOpen} alertCount={alerts.length} alerts={alerts}/><div className="content">{page==='overview'?<Overview/>:page==='inventory'?<Inventory/>:page==='slow'?<SlowMoving/>:page==='excess'?<ExcessStock/>:page==='orders'?<Orders/>:page==='import'?<ImportPage/>:page==='insights'?<Assistant/>:<Placeholder kind={page}/>}<footer>© 2026 Wasel · Distribution Intelligence Platform <span>Reads the PostgreSQL database</span></footer></div></main></div>
}
createRoot(document.getElementById('root')).render(<App/>);
