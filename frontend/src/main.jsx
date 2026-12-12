import React, { useMemo, useState } from 'react';
import { createRoot } from 'react-dom/client';
import {
  LayoutDashboard, Boxes, ClipboardList, Users, Wallet, BrainCircuit,
  Search, Bell, ChevronDown, ArrowUpRight, ArrowDownRight, AlertTriangle,
  TrendingUp, Package, Clock3, CircleHelp, Menu, X, Download, Filter,
  Sparkles, CheckCircle2, Warehouse, Truck, BarChart3
} from 'lucide-react';
import './styles.css';

const stock = [
  { id:'PR-1024', name:'Sunflower oil 1 L', category:'Oils', warehouse:'10th of Ramadan Warehouse', qty:38, min:60, status:'Stockout risk', tone:'danger', sales:142 },
  { id:'PR-1088', name:'Egyptian rice 1 kg', category:'Grains', warehouse:'Cairo Warehouse', qty:94, min:80, status:'Stable', tone:'good', sales:210 },
  { id:'PR-1112', name:'White sugar 1 kg', category:'Staples', warehouse:'10th of Ramadan Warehouse', qty:52, min:70, status:'Low', tone:'warning', sales:186 },
  { id:'PR-1201', name:'Pasta 400 g', category:'Food', warehouse:'Giza Warehouse', qty:310, min:100, status:'Overstocked', tone:'info', sales:44 },
  { id:'PR-1240', name:'Tea 250 g', category:'Beverages', warehouse:'Cairo Warehouse', qty:76, min:50, status:'Stable', tone:'good', sales:98 },
];
const orders = [
  { id:'#WS-2408', customer:'Al Nour Trading', date:'21 Nov 2026', amount:'18,450 EGP', status:'Delivered', tone:'good' },
  { id:'#WS-2407', customer:'Al Madina Supermarket', date:'21 Nov 2026', amount:'12,800 EGP', status:'Preparing', tone:'warning' },
  { id:'#WS-2406', customer:'Al Aman Distribution', date:'20 Nov 2026', amount:'32,100 EGP', status:'Overdue', tone:'danger' },
  { id:'#WS-2405', customer:'Al Khair Markets', date:'20 Nov 2026', amount:'7,650 EGP', status:'Delivered', tone:'good' },
];
const nav = [
  {id:'overview',label:'Overview',icon:LayoutDashboard},
  {id:'inventory',label:'Inventory',icon:Boxes},
  {id:'orders',label:'Orders',icon:ClipboardList},
  {id:'customers',label:'Customers',icon:Users},
  {id:'receivables',label:'Receivables',icon:Wallet},
];
const pageTitles = {...Object.fromEntries(nav.map(n=>[n.id,n.label])), insights:'Wasel AI Assistant'};
function Sidebar({page,setPage,mobileOpen,setMobileOpen}){
  return <aside className={`sidebar ${mobileOpen?'open':''}`}>
    <div className="brand"><div className="brand-mark"><Boxes size={22}/></div><div><b>Wasel</b><small>WASEL INTELLIGENCE</small></div><button className="close-mobile" onClick={()=>setMobileOpen(false)}><X/></button></div>
    <div className="company-switch"><div className="company-avatar">E</div><div><b>Example Distribution Co.</b><small>Trial plan</small></div><ChevronDown size={16}/></div>
    <div className="nav-label">Main menu</div>
    <nav>{nav.map(item=><button key={item.id} onClick={()=>{setPage(item.id);setMobileOpen(false)}} className={`nav-item ${page===item.id?'active':''}`}><item.icon size={18}/><span>{item.label}</span>{item.id==='inventory'&&<i className="nav-count">3</i>}</button>)}</nav>
    <div className="nav-label second">AI insights</div>
    <button className={`nav-item ${page==='insights'?'active':''}`} onClick={()=>{setPage('insights');setMobileOpen(false)}}><BrainCircuit size={18}/><span>Wasel AI Assistant</span><span className="new-dot"/></button>
    <div className="sidebar-bottom"><div className="help-card"><div className="help-icon"><CircleHelp size={18}/></div><b>Need help?</b><p>Our team can help you manage your operations.</p><button onClick={()=>alert('The help center will be available in a later release.')}>Help center <ArrowUpRight size={14}/></button></div><div className="profile"><div className="profile-avatar">H</div><div><b>System Admin</b><small>Company Admin</small></div><ChevronDown size={16}/></div></div>
  </aside>;
}
function Header({title,query,setQuery,showAlerts,setShowAlerts,setMobileOpen}){
  return <header className="topbar"><div className="topbar-start"><button className="mobile-menu" onClick={()=>setMobileOpen(true)}><Menu/></button><div><div className="breadcrumb">Home <span>/</span> {title}</div><h1>{title}</h1></div></div><div className="top-actions"><div className="search-box"><Search size={17}/><input placeholder="Search items, orders, customers..." value={query} onChange={e=>setQuery(e.target.value)}/><kbd>⌘ K</kbd></div><div className="alert-wrap"><button className="icon-btn" onClick={()=>setShowAlerts(!showAlerts)}><Bell size={19}/><i/></button>{showAlerts&&<div className="alert-pop"><b>Notifications</b><p>3 items need a stock review.</p><p>1 order is past its delivery date.</p></div>}</div><div className="top-avatar">H</div></div></header>;
}
function App(){
  const [page,setPage] = useState('overview');
  const [mobileOpen,setMobileOpen] = useState(false);
  const [query,setQuery] = useState('');
  const [showAlerts,setShowAlerts] = useState(false);
  const [period,setPeriod] = useState('Last 30 days');
  const filteredStock = useMemo(()=>stock.filter(x=>`${x.name} ${x.id} ${x.category}`.includes(query)),[query]);
  const title = pageTitles[page] || pageTitles.overview;
  const Metric = ({label,value,change,icon:Icon,kind='up',sub})=><div className="metric-card"><div className="metric-top"><span>{label}</span><div className="metric-icon"><Icon size={19}/></div></div><div className="metric-value">{value}</div><div className="metric-foot"><span className={`change ${kind}`}>{kind==='up'?<ArrowUpRight size={14}/>:<ArrowDownRight size={14}/>} {change}</span><span>{sub}</span></div></div>;
  const StockTable = ({rows})=><div className="table-wrap"><table><thead><tr><th>Item</th><th>Warehouse</th><th>On hand</th><th>Reorder point</th><th>Status</th></tr></thead><tbody>{rows.map(r=><tr key={r.id}><td><div className="product-cell"><div className="product-thumb"><Package size={17}/></div><div><b>{r.name}</b><small>{r.id} · {r.category}</small></div></div></td><td>{r.warehouse}</td><td><b>{r.qty}</b> units</td><td>{r.min} units</td><td><span className={`status ${r.tone}`}>{r.status}</span></td></tr>)}</tbody></table></div>;
  const Overview = ()=><>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot"/> Live dashboard <span className="sample-tag">Demo data</span></div><h2>Good morning, System Admin <span>👋</span></h2><p>Here is how your distribution operations performed over the selected period.</p></div><div className="period-select"><BarChart3 size={16}/><select value={period} onChange={e=>setPeriod(e.target.value)}><option>Last 30 days</option><option>Last 7 days</option><option>This month</option></select><Download size={16}/></div></div>
    <div className="metrics-grid"><Metric label="Total sales" value="842,500" change="12.8%" sub="vs. previous period" icon={TrendingUp}/><Metric label="Orders" value="1,284" change="8.2%" sub="vs. previous period" icon={ClipboardList}/><Metric label="Inventory value" value="1.26M" change="3.4%" sub="vs. previous period" icon={Warehouse} kind="down"/><Metric label="Outstanding receivables" value="186,240" change="5.1%" sub="Follow-up needed" icon={Wallet} kind="down"/></div>
    <div className="main-grid"><section className="panel inventory-panel"><div className="panel-head"><div><h3>Stock health</h3><p>Items that need attention</p></div><button className="text-btn" onClick={()=>setPage('inventory')}>View all items <ArrowUpRight size={15}/></button></div><div className="stock-summary"><div><span className="dot danger-bg"/><b>3</b><small>Need review</small></div><div><span className="dot good-bg"/><b>124</b><small>Stable</small></div><div><span className="dot info-bg"/><b>8</b><small>Overstocked</small></div></div><StockTable rows={filteredStock.slice(0,4)}/></section>
      <section className="panel ai-panel"><div className="ai-heading"><div className="ai-symbol"><Sparkles size={19}/></div><div><h3>Wasel AI Insights</h3><p>Alerts based on operating data</p></div><span className="ai-label">AI INSIGHTS</span></div><div className="insight critical"><div className="insight-icon"><AlertTriangle size={17}/></div><div><b>Sunflower oil may run out</b><p>Current stock may not cover average demand over the next few days.</p><small>Item PR-1024 · Needs review</small></div></div><div className="insight opportunity"><div className="insight-icon"><TrendingUp size={17}/></div><div><b>Review slow-moving stock</b><p>Pasta 400 g sells more slowly than other items in the demo data.</p><small>Item PR-1201 · Review suggested</small></div></div><button className="ai-button" onClick={()=>setPage('insights')}>Explore insights <ArrowUpRight size={16}/></button><div className="ai-disclaimer">These examples are not real forecasts or purchasing decisions.</div></section></div>
    <section className="panel orders-panel"><div className="panel-head"><div><h3>Recent orders</h3><p>Latest activity on the company account</p></div><button className="text-btn" onClick={()=>setPage('orders')}>View all orders <ArrowUpRight size={15}/></button></div><div className="table-wrap"><table><thead><tr><th>Order ID</th><th>Customer</th><th>Date</th><th>Amount</th><th>Status</th></tr></thead><tbody>{orders.slice(0,3).map(o=><tr key={o.id}><td><b className="order-id">{o.id}</b></td><td>{o.customer}</td><td>{o.date}</td><td><b>{o.amount}</b></td><td><span className={`status ${o.tone}`}>{o.status}</span></td></tr>)}</tbody></table></div></section>
  </>;
  const Inventory = ()=><section className="panel full-panel"><div className="panel-head"><div><h3>Items and stock</h3><p>Track stock levels and reorder points</p></div><button className="primary-btn" onClick={()=>alert('File imports will be added in the next phase.')}>＋ Import stock file</button></div><div className="filter-row"><div className="filter-chip"><Filter size={15}/> All warehouses <ChevronDown size={14}/></div><div className="filter-chip">All statuses <ChevronDown size={14}/></div><span className="results-count">{filteredStock.length} items in the demo</span></div><StockTable rows={filteredStock}/></section>;
  const Orders = ()=><section className="panel full-panel"><div className="panel-head"><div><h3>Orders</h3><p>Demo view of order activity</p></div><button className="primary-btn" onClick={()=>alert('Order creation will be added once the API is ready.')}>＋ New order</button></div><div className="table-wrap"><table><thead><tr><th>Order ID</th><th>Customer</th><th>Date</th><th>Amount</th><th>Status</th></tr></thead><tbody>{orders.map(o=><tr key={o.id}><td><b className="order-id">{o.id}</b></td><td>{o.customer}</td><td>{o.date}</td><td><b>{o.amount}</b></td><td><span className={`status ${o.tone}`}>{o.status}</span></td></tr>)}</tbody></table></div></section>;
  const Placeholder = ({kind})=><section className="panel empty-panel"><div className="empty-icon">{kind==='customers'?<Users/>:<Wallet/>}</div><h3>{kind==='customers'?'Customer management':'Track receivables'}</h3><p>This module is on the roadmap and will be built after the core inventory workflow is in place.</p><span className="status info">On the roadmap</span></section>;
  const Insights = ()=><section className="panel full-panel"><div className="panel-head"><div><h3>Wasel AI Assistant</h3><p>Understand risks and review recommendations</p></div><span className="sample-tag">Demo mode</span></div><div className="ai-intro"><div className="ai-symbol large"><BrainCircuit size={28}/></div><div><h2>Clearer decisions based on your data</h2><p>This version shows examples only. Later, Wasel will analyze stock and sales files and show the reason, calculation, and data source behind each alert.</p></div></div><div className="recommendation"><div className="rec-top"><span className="status danger">Stock risk</span><small>Example · PR-1024</small></div><h3>Check sunflower oil stock before the next buying cycle</h3><p>Recorded stock is below the demo reorder point. Check the sales rate and supplier lead time before deciding how much to buy.</p><div className="rec-actions"><button className="primary-btn" onClick={()=>alert('You can approve recommendations once live data is connected.')}>Mark as reviewed</button><button className="secondary-btn" onClick={()=>alert('Calculation details will be available with the recommendation engine.')}>View calculation details</button></div></div><div className="ai-disclaimer">No AI model is connected yet. Real recommendations will only be available after reliable data is connected and the calculations are tested.</div></section>;
  return <div className="app-shell"><Sidebar page={page} setPage={setPage} mobileOpen={mobileOpen} setMobileOpen={setMobileOpen}/>{mobileOpen&&<div className="scrim" onClick={()=>setMobileOpen(false)}/>}<main className="main-content"><Header title={title} query={query} setQuery={setQuery} showAlerts={showAlerts} setShowAlerts={setShowAlerts} setMobileOpen={setMobileOpen}/><div className="content">{page==='overview'?<Overview/>:page==='inventory'?<Inventory/>:page==='orders'?<Orders/>:page==='insights'?<Insights/>:<Placeholder kind={page}/>}<footer>© 2026 Wasel · Distribution Intelligence Platform <span>Prototype in development</span></footer></div></main></div>
}
createRoot(document.getElementById('root')).render(<App/>);
