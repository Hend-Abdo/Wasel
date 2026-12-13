import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { createRoot } from 'react-dom/client';
import {
  LayoutDashboard, Boxes, ClipboardList, Clock3, Package, BrainCircuit,
  Search, Bell, ChevronDown, ArrowUpRight, AlertTriangle, TrendingUp, CircleHelp,
  Menu, X, Download, Filter, Sparkles, CheckCircle2, Warehouse, BarChart3,
  Upload, FileCheck2, AlertCircle, LogOut, Send, RefreshCw, Wallet, UserRound
} from 'lucide-react';
import './styles.css';

// The API base URL. Override it with VITE_API_URL when the API is not on localhost.
const API = (import.meta.env && import.meta.env.VITE_API_URL) || 'http://localhost:5000';
const DAYS = 92;
const TOKEN_KEY = 'wasel.token';

const nf = new Intl.NumberFormat('en-US');
const money = (v) => `EGP ${nf.format(Math.round(Number(v) || 0))}`;
const num = (v, digits = 0) => nf.format(digits ? Number(Number(v).toFixed(digits)) : Math.round(Number(v) || 0));
const day = (v) => (v ? String(v).slice(0, 10) : '—');

const RISK = {
  out:      { label: 'Out of stock', tone: 'danger' },
  critical: { label: 'Critical',     tone: 'danger' },
  high:     { label: 'High risk',    tone: 'warning' },
  medium:   { label: 'Watch',        tone: 'info' },
  ok:       { label: 'Healthy',      tone: 'good' },
  no_sales: { label: 'No recent sale', tone: 'info' },
};
const SLOW = {
  no_sales: { label: 'No sales', tone: 'danger' },
  slow:     { label: 'Slow',     tone: 'warning' },
  watch:    { label: 'On watch', tone: 'info' },
  moving:   { label: 'Moving',   tone: 'good' },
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
const PRODUCT_STATUS = {
  out:       { label: 'Out of stock', tone: 'danger' },
  below_min: { label: 'Below minimum', tone: 'danger' },
  critical:  { label: 'Critical cover', tone: 'warning' },
  no_sales:  { label: 'No recent sale', tone: 'info' },
  excess:    { label: 'Excess cover', tone: 'warning' },
  healthy:   { label: 'Healthy', tone: 'good' },
};

// ---------------------------------------------------------------- session
function readSession() {
  try { return JSON.parse(localStorage.getItem(TOKEN_KEY) || 'null'); } catch { return null; }
}
function saveSession(session) {
  if (session) localStorage.setItem(TOKEN_KEY, JSON.stringify(session));
  else localStorage.removeItem(TOKEN_KEY);
}

/** One place that talks to the API: it carries the token and turns a failure into a message. */
async function api(path, { token, method = 'GET', body, form } = {}) {
  const headers = {};
  if (token) headers.Authorization = `Bearer ${token}`;
  if (body) headers['Content-Type'] = 'application/json';
  const response = await fetch(`${API}${path}`, {
    method, headers, body: form ? form : body ? JSON.stringify(body) : undefined
  });
  const text = await response.text();
  const data = text ? (() => { try { return JSON.parse(text); } catch { return { raw: text }; } })() : null;
  if (!response.ok) {
    const error = new Error((data && (data.error || (data.report && 'That file was already imported.'))) || `HTTP ${response.status}`);
    error.status = response.status;
    error.data = data;
    throw error;
  }
  return data;
}

function Login({ onSignedIn }) {
  const [mode, setMode] = useState('login');
  const [form, setForm] = useState({ email: '', password: '', companyName: '', displayName: '' });
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState(null);
  const [notice, setNotice] = useState(null);
  const [reset, setReset] = useState({ code: '', newPassword: '' });
  const set = (key) => (e) => setForm(f => ({ ...f, [key]: e.target.value }));

  const submit = async (e) => {
    e.preventDefault();
    setBusy(true); setFailure(null);
    try {
      if (mode === 'reset') {
        await api('/api/auth/reset-password', { method: 'POST', body: { email: form.email, code: reset.code, newPassword: reset.newPassword } });
        setMode('login');
        setForm(f => ({ ...f, password: '' }));
        setReset({ code: '', newPassword: '' });
        setNotice('Password changed. Sign in with the new one.');
        return;
      }
      const path = mode === 'login' ? '/api/auth/login' : '/api/auth/register';
      const session = await api(path, { method: 'POST', body: form });
      saveSession(session);
      onSignedIn(session);
    } catch (error) {
      setFailure(error.message);
    } finally {
      setBusy(false);
    }
  };

  return <div className="auth-shell">
    <div className="auth-card">
      <div className="brand auth-brand"><div className="brand-mark"><Boxes size={22} /></div><div><b>Wasel</b><small>WASEL INTELLIGENCE</small></div></div>
      <h2>{mode === 'login' ? 'Sign in to your workspace' : mode === 'register' ? 'Create your company workspace' : 'Set a new password'}</h2>
      <p className="auth-note">
        {mode === 'login'
          ? 'Inventory intelligence for distributors. Every figure comes from your own imported data.'
          : mode === 'register'
            ? 'The first account becomes the owner of the company and can add the rest of the team.'
            : 'Enter the one-time code your company owner gave you. It works once and expires after 30 minutes.'}
      </p>
      {notice && <p className="ask-hint" style={{ marginBottom: '10px' }}>{notice}</p>}
      <form onSubmit={submit} className="auth-form">
        {mode === 'register' && <>
          <label>Company name<input value={form.companyName} onChange={set('companyName')} placeholder="Example Distribution Co." required /></label>
          <label>Your name<input value={form.displayName} onChange={set('displayName')} placeholder="Hend Abdo" /></label>
        </>}
        <label>Email<input type="email" value={form.email} onChange={set('email')} placeholder="you@company.com" required /></label>
        {mode === 'reset'
          ? <>
              <label>Reset code<input value={reset.code} onChange={e => setReset(r => ({ ...r, code: e.target.value }))} placeholder="ABCD-EFGH-JK" required /></label>
              <label>New password<input type="password" value={reset.newPassword} onChange={e => setReset(r => ({ ...r, newPassword: e.target.value }))} placeholder="At least 10 characters, letters and digits" required /></label>
            </>
          : <label>Password<input type="password" value={form.password} onChange={set('password')} placeholder={mode === 'register' ? 'At least 10 characters, letters and digits' : ''} required /></label>}
        {failure && <p className="ask-error"><AlertCircle size={15} /> {failure}</p>}
        <button className="primary-btn auth-submit" disabled={busy}>{busy ? 'Working…' : mode === 'login' ? 'Sign in' : mode === 'register' ? 'Create workspace' : 'Set new password'}</button>
      </form>
      {mode !== 'reset' && <button className="link-btn" onClick={() => { setMode(mode === 'login' ? 'register' : 'login'); setFailure(null); }}>
        {mode === 'login' ? 'New here? Create a company workspace' : 'Already have an account? Sign in'}
      </button>}
      {mode === 'login' && <button className="link-btn" onClick={() => { setMode('reset'); setFailure(null); setNotice(null); }}>Have a reset code from your owner?</button>}
      {mode === 'reset' && <button className="link-btn" onClick={() => { setMode('login'); setFailure(null); }}>Back to sign in</button>}
    </div>
  </div>;
}

/** Loads the read endpoints the dashboard needs, and keeps their loading and error state. */
function useDashboard(token, onUnauthorized) {
  const empty = { loading: true, error: null, health: null, risk: null, replenishment: null, slow: null, excess: null };
  const [state, setState] = useState(empty);

  const load = useCallback(async () => {
    setState(s => ({ ...s, loading: true, error: null }));
    try {
      const get = (path) => api(path, { token });
      const [health, risk, replenishment, slow, excess] = await Promise.all([
        get(`/api/stock-health?days=${DAYS}`),
        get(`/api/stockout-risk?days=${DAYS}&take=200`),
        get(`/api/replenishment?days=${DAYS}&take=200`),
        get(`/api/slow-moving?days=${DAYS}&take=200`),
        get(`/api/excess-stock?days=${DAYS}&take=200`),
      ]);
      setState({ loading: false, error: null, health, risk, replenishment, slow, excess });
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setState({ loading: false, error: error.message || String(error), health: null, risk: null, replenishment: null, slow: null, excess: null });
    }
  }, [token, onUnauthorized]);

  useEffect(() => { load(); }, [load]);
  return { ...state, reload: load };
}

function Sidebar({ page, setPage, mobileOpen, setMobileOpen, alerts, session, onSignOut }) {
  const canImport = session?.user?.role !== 'SalesSupervisor';
  const items = [
    { id: 'overview', label: 'Overview', icon: LayoutDashboard },
    { id: 'inventory', label: 'Inventory', icon: Boxes },
    { id: 'warehouses', label: 'Warehouses', icon: Warehouse },
    ...(session?.user?.role === 'Owner' ? [{ id: 'team', label: 'Team', icon: UserRound }] : []),
    ...(session?.user?.role === 'Owner' ? [{ id: 'audit', label: 'Audit log', icon: ClipboardList }] : []),
    { id: 'orders', label: 'Replenishment', icon: ClipboardList },
    { id: 'slow', label: 'Slow moving', icon: Clock3 },
    { id: 'excess', label: 'Excess stock', icon: Package },
    ...(canImport ? [{ id: 'import', label: 'Import', icon: Upload }] : []),
    ...(canImport ? [{ id: 'documents', label: 'Documents', icon: FileCheck2 }] : []),
  ];
  return <aside className={`sidebar ${mobileOpen ? 'open' : ''}`}>
    <div className="brand"><div className="brand-mark"><Boxes size={22} /></div><div><b>Wasel</b><small>WASEL INTELLIGENCE</small></div><button className="close-mobile" onClick={() => setMobileOpen(false)}><X /></button></div>
    <div className="company-switch"><div className="company-avatar">{(session?.companyName || 'W').slice(0, 1)}</div><div><b>{session?.companyName || 'Company'}</b><small>{session?.user?.role || ''}</small></div><ChevronDown size={16} /></div>
    <div className="nav-label">Main menu</div>
    <nav>{items.map(item => <button key={item.id} onClick={() => { setPage(item.id); setMobileOpen(false); }} className={`nav-item ${page === item.id ? 'active' : ''}`}><item.icon size={18} /><span>{item.label}</span>{item.id === 'inventory' && alerts > 0 && <i className="nav-count">{alerts}</i>}</button>)}</nav>
    <div className="nav-label second">AI insights</div>
    <button className={`nav-item ${page === 'insights' ? 'active' : ''}`} onClick={() => { setPage('insights'); setMobileOpen(false); }}><BrainCircuit size={18} /><span>Wasel AI Assistant</span><span className="new-dot" /></button>
    <div className="sidebar-bottom">
      <div className="help-card"><div className="help-icon"><CircleHelp size={18} /></div><b>Need help?</b><p>Ask the assistant about any figure on these pages.</p><button onClick={() => { setPage('insights'); setMobileOpen(false); }}>Open the assistant <ArrowUpRight size={14} /></button></div>
      <div className="profile"><div className="profile-avatar">{(session?.user?.displayName || 'W').slice(0, 1)}</div><div><b>{session?.user?.displayName || 'Signed in'}</b><small>{session?.user?.email}</small></div><button className="icon-btn" title="Sign out" onClick={onSignOut}><LogOut size={16} /></button></div>
    </div>
  </aside>;
}

function Header({ title, query, setQuery, showAlerts, setShowAlerts, setMobileOpen, alertCount, alerts }) {
  return <header className="topbar"><div className="topbar-start"><button className="mobile-menu" onClick={() => setMobileOpen(true)}><Menu /></button><div><div className="breadcrumb">Home <span>/</span> {title}</div><h1>{title}</h1></div></div><div className="top-actions"><div className="search-box"><Search size={17} /><input placeholder="Search items, warehouses..." value={query} onChange={e => setQuery(e.target.value)} /></div><div className="alert-wrap"><button className="icon-btn" onClick={() => setShowAlerts(!showAlerts)}><Bell size={19} />{alertCount > 0 && <i />}</button>{showAlerts && <div className="alert-pop"><b>Notifications</b>{(alerts || []).map((a, i) => <p key={i}>{a}</p>)}</div>}</div><div className="top-avatar">{(title || 'W').slice(0, 1)}</div></div></header>;
}

function StatusBlock({ loading, error, onRetry, children }) {
  if (loading) return <div className="panel full-panel" style={{ padding: '28px' }}>
    <div className="eyebrow"><span className="live-dot" /> Loading live figures from the database…</div>
    <p style={{ color: '#64748b', marginTop: '8px' }}>Reading the reports for the latest stock snapshot.</p>
  </div>;
  if (error) return <div className="panel full-panel" style={{ padding: '28px' }}>
    <div className="eyebrow" style={{ color: '#b91c1c' }}><AlertTriangle size={16} /> Could not read the API</div>
    <p style={{ marginTop: '8px' }}>The page could not reach <b>{API}</b> ({error}).</p>
    <p style={{ color: '#64748b' }}>Check that the API is running, then try again.</p>
    <button className="primary-btn" style={{ marginTop: '14px' }} onClick={onRetry}>Try again</button>
  </div>;
  return children;
}

const Metric = ({ label, value, sub, note, icon: Icon }) => <div className="metric-card"><div className="metric-top"><span>{label}</span><div className="metric-icon"><Icon size={19} /></div></div><div className="metric-value">{value}</div><div className="metric-foot"><span className="change">{note}</span><span>{sub}</span></div></div>;

const RiskTable = ({ rows }) => <div className="table-wrap"><table><thead><tr><th>Item</th><th>Warehouse</th><th>On hand</th><th>Days of cover</th><th>Lead time</th><th>Status</th></tr></thead><tbody>{rows.map(r => <tr key={`${r.warehouseCode}-${r.sku}`}><td><div className="product-cell"><div className="product-thumb"><Package size={17} /></div><div><b>{r.productName}</b><small>{r.sku} · {r.category || 'Uncategorised'}</small></div></div></td><td>{r.warehouseName}</td><td><b>{num(r.onHand)}</b> units</td><td>{num(r.daysOfCover, 1)} d</td><td>{r.leadTimeDays} d</td><td><span className={`status ${(RISK[r.risk] || RISK.ok).tone}`}>{(RISK[r.risk] || RISK.ok).label}</span></td></tr>)}</tbody></table></div>;

const ReplenTable = ({ rows }) => <div className="table-wrap"><table><thead><tr><th>Item</th><th>Warehouse</th><th>On hand</th><th>Order</th><th>Value</th><th>Priority</th></tr></thead><tbody>{rows.map(r => <tr key={`${r.warehouseCode}-${r.sku}`}><td><div className="product-cell"><div className="product-thumb"><Package size={17} /></div><div><b>{r.productName}</b><small>{r.sku} · {r.supplierName || 'No supplier recorded'}</small></div></div></td><td>{r.warehouseName}</td><td><b>{num(r.onHand)}</b> units</td><td><b>{num(r.recommendedQty)}</b> units</td><td><b>{money(r.orderValue)}</b></td><td><span className={`status ${(PRIORITY[r.priority] || PRIORITY.plan).tone}`}>{(PRIORITY[r.priority] || PRIORITY.plan).label}</span></td></tr>)}</tbody></table></div>;

const SlowTable = ({ rows, windowDays }) => <div className="table-wrap"><table><thead><tr><th>Item</th><th>Warehouse</th><th>On hand</th><th>Sold in {windowDays} d</th><th>Days of cover</th><th>Last sale</th><th>Stock value</th><th>Status</th></tr></thead><tbody>{rows.map(r => <tr key={`${r.warehouseCode}-${r.sku}`}><td><div className="product-cell"><div className="product-thumb"><Package size={17} /></div><div><b>{r.productName}</b><small>{r.sku} · {r.category || 'Uncategorised'}</small></div></div></td><td>{r.warehouseName}</td><td><b>{num(r.onHand)}</b> units</td><td>{num(r.unitsSoldInWindow)} units</td><td>{r.daysOfCover === null ? '—' : `${num(r.daysOfCover, 1)} d`}</td><td>{r.lastSaleDate ? `${r.daysSinceLastSale} d before snapshot` : 'Never in period'}</td><td><b>{money(r.stockValue)}</b></td><td><span className={`status ${(SLOW[r.status] || SLOW.watch).tone}`}>{(SLOW[r.status] || SLOW.watch).label}</span></td></tr>)}</tbody></table></div>;

const ExcessTable = ({ rows }) => <div className="table-wrap"><table><thead><tr><th>Item</th><th>Warehouse</th><th>On hand</th><th>Daily sales</th><th>Days of cover</th><th>Excess units</th><th>Excess value</th><th>Status</th></tr></thead><tbody>{rows.map(r => <tr key={`${r.warehouseCode}-${r.sku}`}><td><div className="product-cell"><div className="product-thumb"><Package size={17} /></div><div><b>{r.productName}</b><small>{r.sku} · {r.category || 'Uncategorised'}</small></div></div></td><td>{r.warehouseName}</td><td><b>{num(r.onHand)}</b> units</td><td>{num(r.avgDailySales, 2)} / day</td><td>{num(r.daysOfCover, 1)} d</td><td><b>{num(r.excessUnits)}</b> units</td><td><b>{money(r.excessValue)}</b></td><td><span className={`status ${(EXCESS[r.status] || EXCESS.excess).tone}`}>{(EXCESS[r.status] || EXCESS.excess).label}</span></td></tr>)}</tbody></table></div>;

// ---------------------------------------------------------------- inventory (real products)
function InventoryPage({ token, onUnauthorized, query, canManage }) {
  const [search, setSearch] = useState(query || '');
  const [category, setCategory] = useState('');
  const [warehouseId, setWarehouseId] = useState('');
  const [status, setStatus] = useState('');
  const [sort, setSort] = useState('value');
  const [page, setPage] = useState(1);
  const [state, setState] = useState({ loading: true, error: null, data: null });
  const [detail, setDetail] = useState({ open: false, loading: false, data: null, error: null });
  const [form, setForm] = useState({ open: false, mode: 'create', saving: false, error: null,
    values: { sku: '', name: '', category: '', unitOfMeasure: 'piece', leadTimeDays: '', preferredSupplierName: '' } });
  const [notice, setNotice] = useState(null);

  const openCreate = () => setForm({ open: true, mode: 'create', saving: false, error: null,
    values: { sku: '', name: '', category: '', unitOfMeasure: 'piece', leadTimeDays: '', preferredSupplierName: '' } });
  const openEdit = (row) => setForm({ open: true, mode: 'edit', productId: row.productId, saving: false, error: null,
    values: { sku: row.sku, name: row.name, category: row.category || '', unitOfMeasure: row.unit || 'piece',
              leadTimeDays: row.leadTimeDays ?? '', preferredSupplierName: row.supplierName || '' } });
  const saveProduct = async (e) => {
    e.preventDefault();
    setForm(f => ({ ...f, saving: true, error: null }));
    try {
      const body = {
        sku: form.values.sku, name: form.values.name, category: form.values.category || null,
        unitOfMeasure: form.values.unitOfMeasure || 'piece',
        leadTimeDays: form.values.leadTimeDays === '' ? null : Number(form.values.leadTimeDays),
        preferredSupplierName: form.values.preferredSupplierName || null
      };
      if (form.mode === 'create') await api('/api/products', { token, method: 'POST', body });
      else await api(`/api/products/${form.productId}`, { token, method: 'PUT', body });
      setNotice(form.mode === 'create' ? `Product ${body.sku} created.` : `Product ${body.sku} saved.`);
      setForm(f => ({ ...f, open: false, saving: false }));
      load();
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setForm(f => ({ ...f, saving: false, error: error.message }));
    }
  };

  useEffect(() => { setSearch(query || ''); setPage(1); }, [query]);

  const load = useCallback(async () => {
    setState(s => ({ ...s, loading: true, error: null }));
    try {
      const params = new URLSearchParams({ days: String(DAYS), page: String(page), pageSize: '25', sort });
      if (search.trim()) params.set('search', search.trim());
      if (category) params.set('category', category);
      if (warehouseId) params.set('warehouseId', warehouseId);
      if (status) params.set('status', status);
      const data = await api(`/api/products?${params.toString()}`, { token });
      setState({ loading: false, error: null, data });
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setState({ loading: false, error: error.message, data: null });
    }
  }, [token, page, sort, search, category, warehouseId, status, onUnauthorized]);

  useEffect(() => { const timer = setTimeout(load, 220); return () => clearTimeout(timer); }, [load]);

  const openProduct = async (row) => {
    setDetail({ open: true, loading: true, data: null, error: null, row });
    try {
      const data = await api(`/api/products/${row.productId}?days=${DAYS}`, { token });
      setDetail({ open: true, loading: false, data, error: null, row });
    } catch (error) {
      setDetail({ open: true, loading: false, data: null, error: error.message, row });
    }
  };

  const d = state.data;
  const pages = d ? Math.max(1, Math.ceil(d.total / d.pageSize)) : 1;
  const asOf = d ? day(d.asOfDate) : '';

  return <>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot" /> Live from PostgreSQL {asOf && <span className="sample-tag">Snapshot {asOf}</span>}</div><h2>Inventory</h2><p>Every product in the company with its stock on the snapshot date, what sold in the last {DAYS} days, and the days of cover that follow from it.</p></div>
      <a className="secondary-btn" href={`${API}/api/stockout-risk/export?days=${DAYS}`} onClick={(e) => { e.preventDefault(); downloadCsv(`/api/stockout-risk/export?days=${DAYS}`, token, 'wasel-stockout-risk.csv'); }}><Download size={15} /> Stockout risk CSV</a>
    </div>
    <section className="panel full-panel">
      <div className="panel-head"><div><h3>Items and stock</h3><p>{d ? `${num(d.total)} of ${num(d.productsInCompany)} products` : 'Loading…'}</p></div><div style={{ display: 'flex', gap: '8px' }}>{canManage && <button className="primary-btn" onClick={openCreate}><Package size={15} /> New product</button>}<button className="secondary-btn" onClick={load}><RefreshCw size={15} /> Refresh</button></div></div>
      {notice && <p className="ask-hint" style={{ margin: '0 18px 10px' }}>{notice}</p>}
      <div className="filter-row inventory-filters">
        <div className="filter-chip"><Search size={15} /><input value={search} onChange={e => { setSearch(e.target.value); setPage(1); }} placeholder="Name, SKU, category or supplier" /></div>
        <div className="filter-chip"><Filter size={15} /><select value={category} onChange={e => { setCategory(e.target.value); setPage(1); }}><option value="">All categories</option>{(d?.categories || []).map(c => <option key={c} value={c}>{c}</option>)}</select></div>
        <div className="filter-chip"><Warehouse size={15} /><select value={warehouseId} onChange={e => { setWarehouseId(e.target.value); setPage(1); }}><option value="">All warehouses</option>{(d?.warehouses || []).map(w => <option key={w.warehouseId} value={w.warehouseId}>{w.name}</option>)}</select></div>
        <div className="filter-chip"><AlertTriangle size={15} /><select value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}><option value="">All statuses</option>{Object.entries(PRODUCT_STATUS).map(([key, v]) => <option key={key} value={key}>{v.label}{(d?.countsByStatus?.[key] ?? 0) > 0 ? ` (${d.countsByStatus[key]})` : ''}</option>)}</select></div>
        <div className="filter-chip"><BarChart3 size={15} /><select value={sort} onChange={e => setSort(e.target.value)}><option value="value">Highest stock value</option><option value="name">Name</option><option value="onhand">Most units</option><option value="cover">Lowest cover</option><option value="sold">Most sold</option></select></div>
      </div>
      {state.error && <p className="ask-error" style={{ margin: '0 18px 12px' }}><AlertCircle size={15} /> {state.error}</p>}
      {state.loading && !d && <p style={{ padding: '0 18px 18px', color: '#64748b' }}>Reading products…</p>}
      {d && <div className="table-wrap"><table><thead><tr><th>Item</th><th>Category</th><th>On hand</th><th>Sold in {DAYS} d</th><th>Days of cover</th><th>Stock value</th><th>Status</th></tr></thead><tbody>
        {d.items.map(r => <tr key={r.productId} className="clickable" onClick={() => openProduct(r)}>
          <td><div className="product-cell"><div className="product-thumb"><Package size={17} /></div><div><b>{r.name}</b><small>{r.sku} · {r.warehouses} {r.warehouses === 1 ? 'warehouse' : 'warehouses'}</small></div></div></td>
          <td>{r.category || 'Uncategorised'}</td>
          <td><b>{num(r.onHand)}</b>{r.belowMinWarehouses > 0 && <small className="cell-note"> {r.belowMinWarehouses} of {r.warehouses} below min</small>}</td>
          <td>{num(r.unitsSoldInWindow)}</td>
          <td>{r.daysOfCover === null ? '—' : `${num(r.daysOfCover, 1)} d`}</td>
          <td><b>{money(r.stockValue)}</b></td>
          <td><span className={`status ${(PRODUCT_STATUS[r.status] || PRODUCT_STATUS.healthy).tone}`}>{(PRODUCT_STATUS[r.status] || PRODUCT_STATUS.healthy).label}</span></td>
        </tr>)}
        {d.items.length === 0 && <tr><td colSpan={7} className="empty-row">No product matches those filters.</td></tr>}
      </tbody></table></div>}
      {d && <div className="pager"><button className="secondary-btn" disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Previous</button><span>Page {d.page} of {pages}</span><button className="secondary-btn" disabled={page >= pages} onClick={() => setPage(p => p + 1)}>Next</button></div>}
    </section>
    {form.open && <div className="drawer-scrim" onClick={() => setForm(f => ({ ...f, open: false }))}>
      <aside className="drawer" onClick={e => e.stopPropagation()}>
        <div className="drawer-head"><div><h3>{form.mode === 'create' ? 'New product' : `Edit ${form.values.sku}`}</h3><p>Master data only. Stock and sales come from imports.</p></div><button className="icon-btn" onClick={() => setForm(f => ({ ...f, open: false }))}><X size={18} /></button></div>
        <form className="auth-form" onSubmit={saveProduct}>
          <label>SKU<input value={form.values.sku} onChange={e => setForm(f => ({ ...f, values: { ...f.values, sku: e.target.value } }))} placeholder="SKU0601" required /></label>
          <label>Name<input value={form.values.name} onChange={e => setForm(f => ({ ...f, values: { ...f.values, name: e.target.value } }))} placeholder="Bottled Water 1.5L" required /></label>
          <label>Category<input value={form.values.category} onChange={e => setForm(f => ({ ...f, values: { ...f.values, category: e.target.value } }))} placeholder="Beverages & Juices" /></label>
          <label>Unit<input value={form.values.unitOfMeasure} onChange={e => setForm(f => ({ ...f, values: { ...f.values, unitOfMeasure: e.target.value } }))} placeholder="piece" /></label>
          <label>Lead time in days<input type="number" min="0" max="365" value={form.values.leadTimeDays} onChange={e => setForm(f => ({ ...f, values: { ...f.values, leadTimeDays: e.target.value } }))} placeholder="7" /></label>
          <label>Preferred supplier<input value={form.values.preferredSupplierName} onChange={e => setForm(f => ({ ...f, values: { ...f.values, preferredSupplierName: e.target.value } }))} placeholder="Delta Distribution Co." /></label>
          {form.error && <p className="ask-error"><AlertCircle size={15} /> {form.error}</p>}
          <button className="primary-btn auth-submit" disabled={form.saving}>{form.saving ? 'Saving…' : form.mode === 'create' ? 'Create product' : 'Save changes'}</button>
        </form>
      </aside>
    </div>}
    {detail.open && <div className="drawer-scrim" onClick={() => setDetail({ open: false })}>
      <aside className="drawer" onClick={e => e.stopPropagation()}>
        <div className="drawer-head"><div><h3>{detail.row?.name}</h3><p>{detail.row?.sku} · {detail.row?.category || 'Uncategorised'}{detail.row?.supplierName ? ` · ${detail.row.supplierName}` : ''}</p></div><div style={{ display: 'flex', gap: '6px' }}>{canManage && <button className="secondary-btn" onClick={() => { setDetail({ open: false }); openEdit(detail.row); }}>Edit</button>}<button className="icon-btn" onClick={() => setDetail({ open: false })}><X size={18} /></button></div></div>
        {detail.loading && <p style={{ color: '#64748b' }}>Reading the product…</p>}
        {detail.error && <p className="ask-error"><AlertCircle size={15} /> {detail.error}</p>}
        {detail.data && <>
          <div className="drawer-metrics">
            <div><span>On hand</span><b>{num(detail.data.onHand)} units</b></div>
            <div><span>Stock value</span><b>{money(detail.data.stockValue)}</b></div>
            <div><span>Sold in {detail.data.windowDays} d</span><b>{num(detail.data.unitsSoldInWindow)}</b></div>
            <div><span>Days of cover</span><b>{detail.data.daysOfCover === null ? '—' : `${num(detail.data.daysOfCover, 1)} d`}</b></div>
            <div><span>Lead time</span><b>{detail.data.leadTimeDays ?? '—'} d</b></div>
            <div><span>Status</span><b>{(PRODUCT_STATUS[detail.data.status] || PRODUCT_STATUS.healthy).label}</b></div>
          </div>
          <h4 className="drawer-title">Stock by warehouse</h4>
          <div className="table-wrap"><table><thead><tr><th>Warehouse</th><th>On hand</th><th>Minimum</th><th>Sold</th><th>Cover</th><th>Last sale</th></tr></thead><tbody>
            {detail.data.warehouses.map(w => <tr key={w.warehouseCode}><td><b>{w.warehouseName}</b><small className="cell-note"> {w.warehouseCode}</small></td><td>{num(w.onHand)}</td><td>{w.minStockQty === null ? '—' : num(w.minStockQty)}{w.belowMin && <span className="status danger" style={{ marginLeft: 6 }}>below</span>}</td><td>{num(w.unitsSoldInWindow)}</td><td>{w.daysOfCover === null ? '—' : `${num(w.daysOfCover, 1)} d`}</td><td>{day(w.lastSaleDate)}</td></tr>)}
          </tbody></table></div>
        </>}
      </aside>
    </div>}
  </>;
}

function downloadCsv(path, token, filename) {
  fetch(`${API}${path}`, { headers: { Authorization: `Bearer ${token}` } })
    .then(r => r.blob())
    .then(blob => {
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url; a.download = filename; a.click();
      URL.revokeObjectURL(url);
    });
}

// ---------------------------------------------------------------- import (upload, preview, history)
function ImportPage({ token, onUnauthorized, onImported }) {
  const [file, setFile] = useState(null);
  const [kind, setKind] = useState('stock');
  const [busy, setBusy] = useState(false);
  const [preview, setPreview] = useState(null);
  const [result, setResult] = useState(null);
  const [failure, setFailure] = useState(null);
  const [history, setHistory] = useState({ loading: true, rows: [], error: null });
  const [openBatch, setOpenBatch] = useState(null);

  const loadHistory = useCallback(async () => {
    setHistory(h => ({ ...h, loading: true, error: null }));
    try {
      const rows = await api('/api/imports', { token });
      setHistory({ loading: false, rows, error: null });
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setHistory({ loading: false, rows: [], error: error.message });
    }
  }, [token, onUnauthorized]);

  useEffect(() => { loadHistory(); }, [loadHistory]);

  const send = async (path) => {
    if (!file) return;
    setBusy(true); setFailure(null); setResult(null);
    if (path.endsWith('/preview')) setPreview(null);
    try {
      const form = new FormData();
      form.append('file', file);
      const data = await api(`/api/imports${path}?type=${kind}`, { token, method: 'POST', form });
      if (path.endsWith('/preview')) setPreview(data);
      else { setResult(data); setPreview(null); loadHistory(); if (onImported) onImported(); }
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      const duplicate = error.data && error.data.duplicate;
      setFailure(duplicate
        ? `This exact file was already imported (batch #${error.data.report.importBatchId}). Nothing was written twice.`
        : error.message || String(error));
    } finally {
      setBusy(false);
    }
  };

  const showBatch = async (batchId) => {
    setOpenBatch({ loading: true, data: null, error: null });
    try {
      const data = await api(`/api/imports/${batchId}`, { token });
      setOpenBatch({ loading: false, data, error: null });
    } catch (error) {
      setOpenBatch({ loading: false, data: null, error: error.message });
    }
  };

  const Report = ({ report }) => <div style={{ marginTop: '16px' }}>
    <div className="filter-row" style={{ flexWrap: 'wrap' }}>
      <span className="results-count">{num(report.totalRows)} rows · {num(report.validRows)} valid · {num(report.warningRows)} warnings · {num(report.errorRows)} errors</span>
      <span className={`status ${report.errorRows > 0 ? 'danger' : 'good'}`}>{report.batchStatus}</span>
    </div>
    {(report.issuesByCode || []).length > 0 && <div className="table-wrap"><table><thead><tr><th>Code</th><th>Severity</th><th>Rows</th></tr></thead><tbody>{report.issuesByCode.map(i => <tr key={i.code}><td><b>{i.code}</b></td><td>{i.severity}</td><td>{i.count}</td></tr>)}</tbody></table></div>}
    {(report.sampleErrors || []).length > 0 && <div style={{ marginTop: '12px' }}><b style={{ fontSize: '13px' }}>First problems</b>{report.sampleErrors.map((e, i) => <p key={i} style={{ color: '#b91c1c', fontSize: '13px', margin: '4px 0' }}>{e}</p>)}</div>}
  </div>;

  return <>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot" /> Validated against the same rules the loader uses</div><h2>Import data</h2><p>Upload a stock snapshot or a sales export, check what the validator found, then commit. Nothing is written until you commit, and a file that was already imported is refused.</p></div></div>
    <section className="panel full-panel"><div className="panel-head"><div><h3>Upload a CSV</h3><p>Stock files match existing SKUs and warehouses; sales files never create products.</p></div></div>
      <div style={{ padding: '0 18px 18px' }}>
        <div className="filter-row" style={{ flexWrap: 'wrap', gap: '10px' }}>
          <div className="filter-chip"><Filter size={15} /><select value={kind} onChange={e => { setKind(e.target.value); setPreview(null); setResult(null); }}><option value="stock">Stock snapshot</option><option value="sales">Sales lines</option></select></div>
          <input type="file" accept=".csv,text/csv" onChange={e => { setFile(e.target.files[0] || null); setPreview(null); setResult(null); }} style={{ fontSize: '13px' }} />
          <button className="primary-btn" disabled={!file || busy} onClick={() => send('/preview')}>{busy ? 'Working…' : 'Validate file'}</button>
          {preview && <button className="secondary-btn" disabled={busy || preview.report.errorRows > 0} onClick={() => send('')}>Import now</button>}
        </div>
        {!file && <p style={{ color: '#64748b', fontSize: '13px', marginTop: '12px' }}>Choose a CSV file. Expected stock columns: as_of_date, warehouse_code, sku, quantity_on_hand. Expected sales columns: sale_date, warehouse_id or warehouse_code, sku, quantity.</p>}
        {failure && <div style={{ marginTop: '14px', color: '#b91c1c' }}><AlertCircle size={16} /> {failure}</div>}
        {preview && <div style={{ marginTop: '14px' }}><div className="eyebrow"><FileCheck2 size={15} /> Validation only, nothing written</div><Report report={preview.report} /></div>}
        {result && <div style={{ marginTop: '14px' }}><div className="eyebrow"><CheckCircle2 size={15} /> {result.written ? 'Imported' : 'Not imported'}</div><Report report={result.report} /></div>}
      </div>
    </section>
    <section className="panel full-panel">
      <div className="panel-head"><div><h3>Import history</h3><p>Every file, its fingerprint and what it wrote.</p></div><button className="secondary-btn" onClick={loadHistory}><RefreshCw size={15} /> Refresh</button></div>
      {history.error && <p className="ask-error" style={{ margin: '0 18px 12px' }}><AlertCircle size={15} /> {history.error}</p>}
      {history.loading && <p style={{ padding: '0 18px 18px', color: '#64748b' }}>Reading history…</p>}
      {!history.loading && <div className="table-wrap"><table><thead><tr><th>File</th><th>Type</th><th>Status</th><th>Rows</th><th>Valid</th><th>Warnings</th><th>Errors</th><th>Uploaded</th><th></th></tr></thead><tbody>
        {history.rows.map(b => <tr key={b.importBatchId}>
          <td><b>{b.fileName}</b><small className="cell-note"> #{b.importBatchId}</small></td>
          <td>{b.importType}</td>
          <td><span className={`status ${b.status === 'Committed' ? 'good' : b.status === 'Failed' ? 'danger' : 'info'}`}>{b.status}</span></td>
          <td>{num(b.totalRows)}</td><td>{num(b.validRows)}</td><td>{num(b.warningRows)}</td><td>{num(b.errorRows)}</td>
          <td>{day(b.uploadedAt)}</td>
          <td><button className="text-btn" onClick={() => showBatch(b.importBatchId)}>Details <ArrowUpRight size={14} /></button></td>
        </tr>)}
        {history.rows.length === 0 && <tr><td colSpan={9} className="empty-row">No file has been imported yet.</td></tr>}
      </tbody></table></div>}
    </section>
    {openBatch && <div className="drawer-scrim" onClick={() => setOpenBatch(null)}>
      <aside className="drawer" onClick={e => e.stopPropagation()}>
        <div className="drawer-head"><div><h3>{openBatch.data ? openBatch.data.fileName : 'Import batch'}</h3><p>{openBatch.data ? `${openBatch.data.importType} · ${openBatch.data.status} · ${day(openBatch.data.uploadedAt)}` : ''}</p></div><button className="icon-btn" onClick={() => setOpenBatch(null)}><X size={18} /></button></div>
        {openBatch.loading && <p style={{ color: '#64748b' }}>Reading the batch…</p>}
        {openBatch.error && <p className="ask-error"><AlertCircle size={15} /> {openBatch.error}</p>}
        {openBatch.data && <>
          <div className="drawer-metrics">
            <div><span>Rows</span><b>{num(openBatch.data.totalRows)}</b></div>
            <div><span>Valid</span><b>{num(openBatch.data.validRows)}</b></div>
            <div><span>Warnings</span><b>{num(openBatch.data.warningRows)}</b></div>
            <div><span>Errors</span><b>{num(openBatch.data.errorRows)}</b></div>
          </div>
          <h4 className="drawer-title">Fingerprint</h4>
          <p className="mono-note">{openBatch.data.fileSha256}</p>
          <h4 className="drawer-title">Issues</h4>
          {openBatch.data.issues.length === 0 && <p style={{ color: '#64748b' }}>No issues recorded for this file.</p>}
          {openBatch.data.issues.length > 0 && <div className="table-wrap"><table><thead><tr><th>Code</th><th>Severity</th><th>Rows</th></tr></thead><tbody>{openBatch.data.issues.map((i, idx) => <tr key={idx}><td><b>{i.code}</b><small className="cell-note"> {i.message}</small></td><td>{i.severity}</td><td>{i.count}</td></tr>)}</tbody></table></div>}
        </>}
      </aside>
    </div>}
  </>;
}

// ---------------------------------------------------------------- assistant (tool calling, follow-ups)
const TOOL_CATALOGUE = [
  { tool: 'stockout_risk', title: 'Stockout risk', ask: 'Which products will run out first, and why?' },
  { tool: 'replenishment', title: 'Replenishment', ask: 'What should I order this week and what will it cost?' },
  { tool: 'slow_moving', title: 'Slow moving', ask: 'Which products are moving slowly?' },
  { tool: 'excess_stock', title: 'Excess stock', ask: 'Where do we hold excess stock?' },
  { tool: 'stock_health', title: 'Stock health', ask: 'What is the stock value on hand by warehouse?' },
];

function AnswerText({ text }) {
  const lines = String(text || '').split(/\n+/).filter(l => l.trim().length > 0);
  const bullets = lines.filter(l => /^[-*•]\s/.test(l.trim()));
  if (bullets.length >= 2) {
    const lead = lines.filter(l => !/^[-*•]\s/.test(l.trim()));
    return <div className="answer-text">{lead.map((l, i) => <p key={`p${i}`}>{l.replace(/\*\*/g, '')}</p>)}<ul>{bullets.map((l, i) => <li key={`b${i}`}>{l.replace(/^[-*•]\s/, '').replace(/\*\*/g, '')}</li>)}</ul></div>;
  }
  return <div className="answer-text">{lines.map((l, i) => <p key={i}>{l.replace(/\*\*/g, '')}</p>)}</div>;
}

function AssistantPage({ token, onUnauthorized }) {
  const [question, setQuestion] = useState('');
  const [thread, setThread] = useState([]);
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState(null);

  useEffect(() => {
    api('/api/assistant/status', { token }).then(setStatus).catch(() => setStatus(null));
  }, [token]);

  const ask = async (text) => {
    const q = (text ?? question).trim();
    if (!q || busy) return;
    const history = thread.flatMap(t => t.a
      ? [{ role: 'user', content: t.q }, { role: 'assistant', content: t.a.answer }]
      : []);
    const entry = { q, a: null, error: null };
    setThread(t => [...t, entry]);
    setQuestion('');
    setBusy(true);
    try {
      const data = await api(`/api/assistant/ask?days=${DAYS}`, { token, method: 'POST', body: { question: q, history } });
      setThread(t => t.map(x => (x === entry ? { q, a: data, error: null } : x)));
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setThread(t => t.map(x => (x === entry ? { q, a: null, error: error.message } : x)));
    } finally {
      setBusy(false);
    }
  };

  // The badge must describe what actually happened on the last call, not what the configuration says:
  // a configured model that fails falls back to the rules engine, and the badge has to say so.
  const lastAnswer = [...thread].reverse().find(t => t.a)?.a || null;
  const mode = !status ? null
    : !status.configured ? { label: 'rules engine, no model key', tone: 'info' }
    : lastAnswer && !lastAnswer.modelUsed ? { label: 'model unreachable, rules engine answered', tone: 'warning' }
    : lastAnswer ? { label: 'model connected', tone: 'good' }
    : { label: 'model connected, not asked yet', tone: 'good' };

  return <>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot" /> Reads the database on every question</div><h2>Ask the data</h2><p>Every figure in an answer is the result of a query the backend ran. The assistant picks the query, explains what came back, and keeps the thread when you follow up.</p></div></div>
    <div className="assistant-grid">
      <div>
        <section className="panel">
          <div className="panel-head"><div><h3>Your question</h3><p>Plain language, English or Arabic. It maps to one of five queries.</p></div>{mode && <span className={`status ${mode.tone}`}>{mode.label}</span>}</div>
          <div className="ask-row">
            <input value={question} onChange={e => setQuestion(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') ask(); }}
                   placeholder="For example: which products are slow moving, and why?" className="ask-input" />
            <button className="primary-btn" disabled={busy || !question.trim()} onClick={() => ask()}>{busy ? 'Running…' : <><Send size={15} /> Ask</>}</button>
          </div>
          {busy && <p className="ask-hint">Running the query against PostgreSQL and writing the explanation…</p>}
          {!busy && thread.length === 0 && <p className="ask-hint">Pick one of the five queries on the right to see it work, then follow up in the same thread.</p>}
        </section>

        {thread.map((entry, index) => <section className="panel answer-panel" key={index}>
          <div className="panel-head"><div><h3>{entry.q}</h3><p>{entry.a ? <>Answered by <b>{entry.a.tool}</b> · {entry.a.modelUsed ? entry.a.model : (entry.a.model || '').startsWith('model unavailable') ? 'rules engine (model unavailable)' : 'rules engine, no model key'}</> : 'Working…'}</p></div>{entry.a && <span className="status info">{entry.a.tool}</span>}</div>
          {entry.error && <p className="ask-error"><AlertCircle size={15} /> {entry.error}</p>}
          {entry.a && <>
            <AnswerText text={entry.a.answer} />
            {(entry.a.warnings || []).length > 0 && <p className="ask-hint">{entry.a.warnings.join(' ')}</p>}
            <div className="answer-facts"><h4>Figures the query returned</h4><ul>{entry.a.facts.map((f, i) => <li key={i}>{f}</li>)}</ul></div>
            {Array.isArray(entry.a.data) && entry.a.data.length > 0 && (() => {
              const rows = entry.a.data;
              const columns = Object.keys(rows[0]).slice(0, 6);
              return <div className="table-wrap"><table><thead><tr>{columns.map(c => <th key={c}>{c.replace(/([A-Z])/g, ' $1')}</th>)}</tr></thead><tbody>
                {rows.slice(0, 6).map((r, i) => <tr key={i}>{columns.map(c => <td key={c}>{r[c] === null || r[c] === undefined ? '—' : typeof r[c] === 'number' ? num(r[c], Number.isInteger(r[c]) ? 0 : 2) : String(r[c])}</td>)}</tr>)}
              </tbody></table></div>;
            })()}
            <p className="answer-source">Source: {entry.a.source}. {entry.a.modelUsed ? 'The model chose the query and wrote the explanation; every figure came from the query result.' : 'No model key is configured, so the rules engine chose the query and the sentence is a template over the same figures.'}</p>
          </>}
        </section>)}
      </div>

      <aside className="panel tools-panel">
        <div className="panel-head"><div><h3>What it can answer</h3><p>Five queries, the same ones the dashboard uses</p></div></div>
        <ul className="tool-list">
          {TOOL_CATALOGUE.map(t => <li key={t.tool}><button className="tool-item" onClick={() => ask(t.ask)}><span className="tool-title">{t.title}</span><span className="tool-ask">{t.ask}</span><span className="tool-source">{t.tool}</span></button></li>)}
        </ul>
        <p className="answer-source">{mode && mode.tone === 'warning' ? `The configured model (${status.model}) could not be reached on the last question, so the rules engine answered instead. The figures still come from the same queries.` : status && status.configured ? `Model: ${status.model}. The model never computes a figure: it calls one of these five tools and explains the result.` : 'No model key is configured, so the rules engine answers. Add WASEL_LLM_API_KEY to let a model choose the query and write the explanation.'}</p>
        {thread.length > 0 && <button className="secondary-btn" style={{ margin: '0 16px 16px' }} onClick={() => setThread([])}>Start a new thread</button>}
      </aside>
    </div>
  </>;
}


// ---------------------------------------------------------------- warehouses
function WarehousesPage({ token, onUnauthorized, canManage }) {
  const [state, setState] = useState({ loading: true, error: null, data: null });
  const [form, setForm] = useState({ open: false, mode: 'create', saving: false, error: null, values: { code: '', name: '', isActive: true } });

  const load = useCallback(async () => {
    setState(s => ({ ...s, loading: true, error: null }));
    try {
      const data = await api(`/api/warehouses?days=${DAYS}`, { token });
      setState({ loading: false, error: null, data });
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setState({ loading: false, error: error.message, data: null });
    }
  }, [token, onUnauthorized]);

  useEffect(() => { load(); }, [load]);

  const save = async (e) => {
    e.preventDefault();
    setForm(f => ({ ...f, saving: true, error: null }));
    try {
      const body = { code: form.values.code, name: form.values.name, isActive: form.values.isActive };
      if (form.mode === 'create') await api('/api/warehouses', { token, method: 'POST', body });
      else await api(`/api/warehouses/${form.warehouseId}`, { token, method: 'PUT', body });
      setForm(f => ({ ...f, open: false, saving: false }));
      load();
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setForm(f => ({ ...f, saving: false, error: error.message }));
    }
  };

  const rows = state.data?.warehouses || [];
  return <>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot" /> Live from PostgreSQL</div><h2>Warehouses</h2><p>Every branch with its stock on the snapshot date. Codes and names are master data; the figures come from the imported stock and sales.</p></div>{canManage && <button className="primary-btn" onClick={() => setForm({ open: true, mode: 'create', saving: false, error: null, values: { code: '', name: '', isActive: true } })}><Warehouse size={15} /> New warehouse</button>}</div>
    <section className="panel full-panel">
      <div className="panel-head"><div><h3>Branches</h3><p>{rows.length} warehouses</p></div><button className="secondary-btn" onClick={load}><RefreshCw size={15} /> Refresh</button></div>
      {state.error && <p className="ask-error" style={{ margin: '0 18px 12px' }}><AlertCircle size={15} /> {state.error}</p>}
      {state.loading && !state.data && <p style={{ padding: '0 18px 18px', color: '#64748b' }}>Reading warehouses…</p>}
      {state.data && <div className="table-wrap"><table><thead><tr><th>Warehouse</th><th>Products</th><th>Units on hand</th><th>Stock value</th><th>Below minimum</th><th>Sold in {DAYS} d</th><th>Days of cover</th><th></th></tr></thead><tbody>
        {rows.map(w => <tr key={w.warehouseId}>
          <td><div className="product-cell"><div className="product-thumb"><Warehouse size={17} /></div><div><b>{w.name}</b><small>{w.code}{w.isActive === false ? ' · inactive' : ''}</small></div></div></td>
          <td>{num(w.products)}</td>
          <td><b>{num(w.unitsOnHand)}</b></td>
          <td><b>{money(w.stockValue)}</b></td>
          <td>{num(w.belowMinStock)}</td>
          <td>{num(w.unitsSoldInWindow)}</td>
          <td>{w.daysOfCover === null ? '—' : `${num(w.daysOfCover, 1)} d`}</td>
          <td>{canManage && <button className="text-btn" onClick={() => setForm({ open: true, mode: 'edit', warehouseId: w.warehouseId, saving: false, error: null, values: { code: w.code, name: w.name, isActive: w.isActive !== false } })}>Edit <ArrowUpRight size={14} /></button>}</td>
        </tr>)}
      </tbody></table></div>}
    </section>
    {form.open && <div className="drawer-scrim" onClick={() => setForm(f => ({ ...f, open: false }))}>
      <aside className="drawer" onClick={e => e.stopPropagation()}>
        <div className="drawer-head"><div><h3>{form.mode === 'create' ? 'New warehouse' : `Edit ${form.values.code}`}</h3><p>The code is what the import file matches on.</p></div><button className="icon-btn" onClick={() => setForm(f => ({ ...f, open: false }))}><X size={18} /></button></div>
        <form className="auth-form" onSubmit={save}>
          <label>Code<input value={form.values.code} onChange={e => setForm(f => ({ ...f, values: { ...f.values, code: e.target.value } }))} placeholder="BR11" required /></label>
          <label>Name<input value={form.values.name} onChange={e => setForm(f => ({ ...f, values: { ...f.values, name: e.target.value } }))} placeholder="Zamalek Branch" required /></label>
          {form.mode === 'edit' && <label style={{ flexDirection: 'row', alignItems: 'center', gap: '8px' }}><input type="checkbox" checked={form.values.isActive} onChange={e => setForm(f => ({ ...f, values: { ...f.values, isActive: e.target.checked } }))} style={{ width: 'auto' }} /> Active</label>}
          {form.error && <p className="ask-error"><AlertCircle size={15} /> {form.error}</p>}
          <button className="primary-btn auth-submit" disabled={form.saving}>{form.saving ? 'Saving…' : form.mode === 'create' ? 'Create warehouse' : 'Save changes'}</button>
        </form>
      </aside>
    </div>}
  </>;
}


// ---------------------------------------------------------------- team (owner)
function TeamPage({ token, onUnauthorized, session }) {
  const [state, setState] = useState({ loading: true, error: null, users: [] });
  const [issued, setIssued] = useState(null);
  const [busyId, setBusyId] = useState(null);
  const [form, setForm] = useState({ open: false, displayName: '', email: '', role: 'SalesSupervisor', password: '', error: null, busy: false });
  const isOwner = session?.user?.role === 'Owner';

  const createMember = async () => {
    setForm(f => ({ ...f, busy: true, error: null }));
    try {
      await api('/api/auth/users', { token, method: 'POST', body: { email: form.email.trim(), displayName: form.displayName.trim(), password: form.password, role: form.role } });
      setForm({ open: false, displayName: '', email: '', role: 'SalesSupervisor', password: '', error: null, busy: false });
      await load();
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setForm(f => ({ ...f, busy: false, error: error.message }));
    }
  };

  const setRole = async (u, role) => {
    if (role === u.role) return;
    setBusyId(u.userId);
    try {
      await api(`/api/auth/users/${u.userId}/role`, { token, method: 'POST', body: { role } });
      await load();
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setIssued({ error: error.message });
      await load();
    } finally {
      setBusyId(null);
    }
  };

  const removeMember = async (u) => {
    if (!window.confirm(`Remove ${u.displayName} from this company? They keep their account and history but can no longer sign in here.`)) return;
    setBusyId(u.userId);
    try {
      await api(`/api/auth/users/${u.userId}`, { token, method: 'DELETE' });
      await load();
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setIssued({ error: error.message });
    } finally {
      setBusyId(null);
    }
  };

  const setActive = async (u, active) => {
    setBusyId(u.userId);
    try {
      const data = await api(`/api/auth/users/${u.userId}/${active ? 'activate' : 'deactivate'}`, { token, method: 'POST' });
      if (data && data.code) setIssued({ ...data, displayName: u.displayName });
      await load();
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setIssued({ error: error.message });
    } finally {
      setBusyId(null);
    }
  };

  const load = useCallback(async () => {
    setState(s => ({ ...s, loading: true, error: null }));
    try {
      const data = await api('/api/auth/users', { token });
      setState({ loading: false, error: null, users: data.users });
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setState({ loading: false, error: error.message, users: [] });
    }
  }, [token, onUnauthorized]);

  useEffect(() => { load(); }, [load]);

  const issue = async (user) => {
    setBusyId(user.userId); setIssued(null);
    try {
      const data = await api(`/api/auth/users/${user.userId}/reset-code`, { token, method: 'POST' });
      setIssued(data);
      load();
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setIssued({ error: error.message });
    } finally {
      setBusyId(null);
    }
  };

  return <>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot" /> Company members</div><h2>Team</h2><p>Who can sign in to this company, and their role. A password reset is a one-time code you hand over yourself; nothing is emailed.</p></div></div>
    {issued && !issued.error && <section className="panel" style={{ borderColor: '#a7f3d0', marginBottom: '14px' }}>
      <div className="panel-head"><div><h3>Reset code for {issued.displayName}</h3><p>Shown once. Give it to them directly; it expires {day(issued.expiresAt)} at {String(issued.expiresAt).slice(11, 16)} UTC.</p></div><button className="icon-btn" onClick={() => setIssued(null)}><X size={18} /></button></div>
      <div style={{ padding: '0 18px 18px', display: 'flex', alignItems: 'center', gap: '12px', flexWrap: 'wrap' }}>
        <code style={{ fontSize: '20px', letterSpacing: '.08em', background: '#f1f5f9', padding: '10px 14px', borderRadius: '10px' }}>{issued.code}</code>
        <button className="secondary-btn" onClick={() => navigator.clipboard && navigator.clipboard.writeText(issued.code)}>Copy</button>
        <span className="ask-hint" style={{ margin: 0 }}>It cannot be shown again. Issue a new one if it is lost.</span>
      </div>
    </section>}
    {issued && issued.error && <p className="ask-error" style={{ margin: '0 0 12px' }}><AlertCircle size={15} /> {issued.error}</p>}
    <section className="panel" style={{ marginBottom: '14px' }}>
      <div className="panel-head"><div><h3>Add a person</h3><p>Give them a starting password and tell them to change it once they sign in.</p></div>
        {!form.open && <button className="primary-btn" onClick={() => setForm(f => ({ ...f, open: true, error: null }))}><UserRound size={14} /> New member</button>}</div>
      {form.open && <form className="auth-form" onSubmit={e => { e.preventDefault(); createMember(); }}>
        <label>Name<input value={form.displayName} onChange={e => setForm(f => ({ ...f, displayName: e.target.value }))} placeholder="Full name" /></label>
        <label>Email<input value={form.email} onChange={e => setForm(f => ({ ...f, email: e.target.value }))} placeholder="name@company.com" /></label>
        <label>Role<select value={form.role} onChange={e => setForm(f => ({ ...f, role: e.target.value }))}>
          {['Owner', 'OperationsManager', 'WarehouseManager', 'SalesSupervisor'].map(r => <option key={r} value={r}>{r}</option>)}
        </select></label>
        <label>Starting password<input type="password" value={form.password} onChange={e => setForm(f => ({ ...f, password: e.target.value }))} placeholder="At least 10 characters" /></label>
        <div style={{ display: 'flex', gap: '8px' }}>
          <button className="primary-btn" type="submit" disabled={form.busy}>{form.busy ? 'Adding…' : 'Add member'}</button>
          <button className="secondary-btn" type="button" onClick={() => setForm({ open: false, displayName: '', email: '', role: 'SalesSupervisor', password: '', error: null, busy: false })}>Cancel</button>
        </div>
      </form>}
      {form.error && <p className="ask-error" style={{ margin: '10px 0 0' }}><AlertCircle size={15} /> {form.error}</p>}
    </section>
    <section className="panel full-panel">
      <div className="panel-head"><div><h3>People</h3><p>{state.users.length} members</p></div><button className="secondary-btn" onClick={load}><RefreshCw size={15} /> Refresh</button></div>
      {state.error && <p className="ask-error" style={{ margin: '0 18px 12px' }}><AlertCircle size={15} /> {state.error}</p>}
      {state.loading && !state.users.length && <p style={{ padding: '0 18px 18px', color: '#64748b' }}>Reading members…</p>}
      {state.users.length > 0 && <div className="table-wrap"><table><thead><tr><th>Person</th><th>Role</th><th>Status</th><th>Last sign-in</th><th></th></tr></thead><tbody>
        {state.users.map(u => <tr key={u.userId}>
          <td><div className="product-cell"><div className="product-thumb"><UserRound size={17} /></div><div><b>{u.displayName}</b><small>{u.email}</small></div></div></td>
          <td>{isOwner && u.userId !== session?.user?.userId && !/^system@/i.test(u.email || '')
            ? <select value={u.role} disabled={busyId === u.userId} onChange={e => setRole(u, e.target.value)} style={{ fontSize: '12px', padding: '4px 6px' }}>
                {['Owner', 'OperationsManager', 'WarehouseManager', 'SalesSupervisor'].map(r => <option key={r} value={r}>{r}</option>)}
              </select>
            : u.role}</td>
          <td><span className={`status ${u.isActive ? 'good' : 'danger'}`}>{u.isActive ? 'Active' : 'Inactive'}</span></td>
          <td>{u.lastLoginAt ? day(u.lastLoginAt) : 'Never'}</td>
          <td style={{ textAlign: 'right', whiteSpace: 'nowrap' }}>{isOwner && u.isActive && <button className="text-btn" disabled={busyId === u.userId} onClick={() => issue(u)}>{busyId === u.userId ? 'Issuing…' : 'Reset password'} <ArrowUpRight size={14} /></button>}
            {isOwner && u.userId !== session?.user?.userId && !/^system@/i.test(u.email || '') && (u.isActive
              ? <button className="text-btn" disabled={busyId === u.userId} onClick={() => setActive(u, false)}>Deactivate</button>
              : <button className="text-btn" disabled={busyId === u.userId} onClick={() => setActive(u, true)}>Reactivate</button>)}
            {isOwner && u.userId !== session?.user?.userId && !/^system@/i.test(u.email || '') &&
              <button className="text-btn" style={{ color: '#b4553f' }} disabled={busyId === u.userId} onClick={() => removeMember(u)}>Remove</button>}</td>
        </tr>)}
      </tbody></table></div>}
    </section>
  </>;
}

// ---------------------------------------------------------------- documents
function DocumentsPage({ token, onUnauthorized }) {
  const [state, setState] = useState({ loading: true, error: null, documents: [], semanticSearch: false });
  const [file, setFile] = useState(null);
  const [sample, setSample] = useState(false);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState(null);

  const load = useCallback(async () => {
    setState(s => ({ ...s, loading: true, error: null }));
    try {
      const data = await api('/api/documents', { token });
      setState({ loading: false, error: null, documents: data.documents || [], semanticSearch: !!data.semanticSearch });
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setState({ loading: false, error: error.message, documents: [], semanticSearch: false });
    }
  }, [token, onUnauthorized]);

  useEffect(() => { load(); }, [load]);

  const upload = async () => {
    if (!file) return;
    setBusy(true); setNotice(null);
    try {
      const body = new FormData();
      body.append('file', file);
      if (sample) body.append('sample', 'true');
      const result = await api('/api/documents', { token, method: 'POST', form: body });
      setNotice({ ok: true, text: `${result.fileName}: ${result.chunks} passage(s) from ${result.pages} page(s). ${result.note}` });
      setFile(null);
      await load();
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setNotice({ ok: false, text: error.message });
    } finally {
      setBusy(false);
    }
  };

  const remove = async (doc) => {
    if (!window.confirm(`Remove ${doc.fileName}? The assistant will stop quoting it.`)) return;
    try {
      await api(`/api/documents/${doc.supplierDocumentId}`, { token, method: 'DELETE' });
      await load();
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setNotice({ ok: false, text: error.message });
    }
  };

  return <>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot" /> What the assistant may read</div><h2>Documents</h2><p>Supplier price lists and contracts. The assistant quotes them with the file name and page, and never uses them for stock figures.</p></div></div>
    <section className="panel" style={{ marginBottom: '14px' }}>
      <div className="panel-head"><div><h3>Add a document</h3><p>PDF, text, markdown or csv, up to 8 MB. Scanned PDFs have no text to read.</p></div></div>
      <div style={{ display: 'flex', gap: '10px', alignItems: 'center', flexWrap: 'wrap' }}>
        <label className="secondary-btn" style={{ display: 'inline-flex', alignItems: 'center', gap: '7px', cursor: 'pointer' }}>
          <Upload size={15} /> {file ? file.name : 'Choose a file'}
          <input type="file" style={{ display: 'none' }} accept=".pdf,.txt,.md,.csv,application/pdf,text/plain" onChange={e => setFile(e.target.files?.[0] || null)} />
        </label>
        <label style={{ display: 'flex', alignItems: 'center', gap: '6px', fontSize: '12px', color: '#64748b' }}>
          <input type="checkbox" checked={sample} onChange={e => setSample(e.target.checked)} /> Mark as a sample document
        </label>
        <button className="primary-btn" disabled={!file || busy} onClick={upload}>{busy ? 'Reading…' : 'Upload'}</button>
      </div>
      {notice && <p className={notice.ok ? 'ask-hint' : 'ask-error'} style={{ margin: '10px 0 0' }}>{notice.ok ? null : <AlertCircle size={15} />} {notice.text}</p>}
    </section>
    <section className="panel full-panel">
      <div className="panel-head"><div><h3>Uploaded documents <span className={`status ${state.semanticSearch ? 'good' : 'danger'}`} style={{ marginInlineStart: '8px', verticalAlign: 'middle' }}>{state.semanticSearch ? 'Semantic search on' : 'Keyword search only'}</span></h3><p>{state.documents.length} file(s). {state.semanticSearch ? 'Questions are matched by meaning, using embeddings.' : 'No model key, so questions are matched by keyword. Set WASEL_LLM_API_KEY to search by meaning.'}</p></div><button className="secondary-btn" onClick={load}><RefreshCw size={15} /> Refresh</button></div>
      {state.error && <p className="ask-error" style={{ margin: '0 0 12px' }}><AlertCircle size={15} /> {state.error}</p>}
      {state.loading && !state.documents.length && <p style={{ color: '#64748b' }}>Reading…</p>}
      {!state.loading && !state.documents.length && !state.error && <p style={{ color: '#64748b' }}>No documents yet. Upload a price list or a contract and ask the assistant about it.</p>}
      {state.documents.length > 0 && <div className="table-wrap"><table><thead><tr><th>File</th><th>Pages</th><th>Passages</th><th>Uploaded</th><th></th></tr></thead><tbody>
        {state.documents.map(d => <tr key={d.supplierDocumentId}>
          <td><div className="product-cell"><div className="product-thumb"><FileCheck2 size={17} /></div><div><b>{d.fileName}</b><small>{d.isSample ? 'sample document' : d.contentType}</small></div></div></td>
          <td>{d.pageCount}</td>
          <td>{d.chunkCount}</td>
          <td>{d.uploadedAt ? day(d.uploadedAt) : '—'}</td>
          <td style={{ textAlign: 'right' }}><button className="text-btn" style={{ color: '#b4553f' }} onClick={() => remove(d)}>Remove</button></td>
        </tr>)}
      </tbody></table></div>}
    </section>
  </>;
}

// ---------------------------------------------------------------- audit log
function AuditPage({ token, onUnauthorized }) {
  const PAGE = 50;
  const [state, setState] = useState({ loading: true, error: null, entries: [], actions: [], total: 0, skip: 0 });
  const [filter, setFilter] = useState('');

  const load = useCallback(async (skip = 0) => {
    setState(s => ({ ...s, loading: true, error: null, skip }));
    try {
      const params = new URLSearchParams({ take: String(PAGE), skip: String(skip) });
      if (filter) params.set('eventType', filter);
      const data = await api(`/api/audit?${params.toString()}`, { token });
      setState({ loading: false, error: null, entries: data.entries || [], actions: data.actions || [], total: data.total || 0, skip });
    } catch (error) {
      if (error.status === 401) onUnauthorized();
      setState({ loading: false, error: error.message, entries: [], actions: [], total: 0, skip });
    }
  }, [token, filter, onUnauthorized]);

  useEffect(() => { load(0); }, [load]);

  const first = state.total === 0 ? 0 : state.skip + 1;
  const last = state.skip + state.entries.length;
  const canGoNewer = state.skip > 0;
  const canGoOlder = last < state.total;

  return <>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot" /> Who changed what</div><h2>Audit log</h2><p>Every write the app records, newest first. Read-only.</p></div></div>
    <section className="panel full-panel">
      <div className="panel-head"><div><h3>Recorded actions</h3><p>{state.total === 0 ? 'Nothing recorded yet' : `Showing ${first}–${last} of ${state.total}`}{filter ? ` · ${filter}` : ''}</p></div>
        <div style={{ display: 'flex', gap: '8px', alignItems: 'center' }}>
          <select value={filter} onChange={e => setFilter(e.target.value)} style={{ fontSize: '12px', padding: '6px 8px' }}>
            <option value="">All actions</option>
            {state.actions.map(a => <option key={a} value={a}>{a}</option>)}
          </select>
          <button className="secondary-btn" onClick={() => load(state.skip)}><RefreshCw size={15} /> Refresh</button>
        </div></div>
      {state.error && <p className="ask-error" style={{ margin: '0 0 12px' }}><AlertCircle size={15} /> {state.error}</p>}
      {state.loading && !state.entries.length && <p style={{ color: '#64748b' }}>Reading the log…</p>}
      {state.entries.length > 0 && <div className="table-wrap"><table><thead><tr><th>When</th><th>Who</th><th>Action</th><th>Target</th><th>Detail</th></tr></thead><tbody>
        {state.entries.map(e => <tr key={e.auditLogId}>
          <td style={{ whiteSpace: 'nowrap' }}>{e.occurredAt ? `${day(e.occurredAt)} ${String(e.occurredAt).slice(11, 16)}` : '—'}</td>
          <td><b>{e.actorName || e.actorEmail || (e.actorType === 'System' ? 'System' : 'Unknown')}</b>{e.actorEmail && e.actorName ? <small style={{ display: 'block', color: '#8a96a8' }}>{e.actorEmail}</small> : null}</td>
          <td><code style={{ fontSize: '11px' }}>{e.eventType}</code></td>
          <td>{e.entityType ? `${e.entityType}${e.entityId ? ` #${e.entityId}` : ''}` : '—'}</td>
          <td style={{ maxWidth: '320px', overflow: 'hidden', textOverflow: 'ellipsis' }}>{e.detailsJson || '—'}</td>
        </tr>)}
      </tbody></table></div>}
      {!state.loading && !state.entries.length && !state.error && <p style={{ color: '#64748b' }}>Nothing recorded yet.</p>}
      {state.total > 0 && <div style={{ display: 'flex', gap: '8px', alignItems: 'center', justifyContent: 'flex-end', marginTop: '14px' }}>
        <button className="secondary-btn" disabled={!canGoNewer || state.loading} onClick={() => load(Math.max(0, state.skip - PAGE))}>Newer</button>
        <button className="secondary-btn" disabled={!canGoOlder || state.loading} onClick={() => load(state.skip + PAGE)}>Older</button>
      </div>}
    </section>
  </>;
}

// ---------------------------------------------------------------- app
function App() {
  const [session, setSession] = useState(readSession());
  const [page, setPage] = useState('overview');
  const [mobileOpen, setMobileOpen] = useState(false);
  const [query, setQuery] = useState('');
  const [showAlerts, setShowAlerts] = useState(false);

  const signOut = useCallback(() => { saveSession(null); setSession(null); }, []);
  const onUnauthorized = useCallback(() => { saveSession(null); setSession(null); }, []);
  const token = session?.token;
  const dash = useDashboard(token, onUnauthorized);
  const { loading, error, health, risk, replenishment, slow, excess, reload } = dash;

  const asOf = day(health?.asOfDate) || '—';
  const canManage = ['Owner', 'OperationsManager', 'WarehouseManager'].includes(session?.user?.role);
  const titles = { overview: 'Overview', inventory: 'Inventory', warehouses: 'Warehouses', team: 'Team', audit: 'Audit log', documents: 'Documents', orders: 'Replenishment', slow: 'Slow moving', excess: 'Excess stock', import: 'Import data', insights: 'Wasel AI Assistant' };

  const totals = useMemo(() => {
    const warehouses = health?.warehouses || [];
    return {
      units: warehouses.reduce((s, w) => s + Number(w.unitsOnHand || 0), 0),
      value: warehouses.reduce((s, w) => s + Number(w.stockValue || 0), 0),
      belowMin: warehouses.reduce((s, w) => s + Number(w.belowMinStock || 0), 0),
      noSales: warehouses.reduce((s, w) => s + Number(w.noSalesInWindow || 0), 0),
      warehouses: warehouses.length,
    };
  }, [health]);

  const counts = risk?.countsByRisk || {};
  const needReview = (counts.out || 0) + (counts.critical || 0) + (counts.high || 0);

  const match = (row) => {
    const q = query.trim().toLowerCase();
    if (!q) return true;
    return `${row.productName} ${row.sku} ${row.warehouseName} ${row.category || ''} ${row.supplierName || ''}`.toLowerCase().includes(q);
  };
  const riskRows = (risk?.items || []).filter(match);
  const replRows = (replenishment?.items || []).filter(match);
  const slowRows = (slow?.items || []).filter(match);
  const excessRows = (excess?.items || []).filter(match);

  const alerts = useMemo(() => {
    if (loading) return [];
    if (error) return ['The dashboard cannot reach the API.'];
    const top = riskRows[0];
    const list = [`${num(needReview)} product/warehouse pairs need a stock review.`];
    if (top) list.push(`${top.productName} (${top.sku}) at ${top.warehouseName}: ${num(top.daysOfCover, 1)} days of cover.`);
    if (replenishment) list.push(`${num(replenishment.itemsToOrder)} suggested order lines, ${money(replenishment.totalOrderValue)}.`);
    return list;
  }, [loading, error, needReview, riskRows, replenishment]);

  if (!session) return <Login onSignedIn={(s) => { setSession(s); setPage('overview'); }} />;

  const Overview = () => <StatusBlock loading={loading} error={error} onRetry={reload}>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot" /> Live from PostgreSQL <span className="sample-tag">Snapshot {asOf}</span></div><h2>Good morning, {(session.user?.displayName || session.user?.email?.split('@')[0] || session.user?.role || 'there').split(' ')[0]}</h2><p>Stock as of {asOf}, with sales from the last {DAYS} days.</p></div><div className="period-select"><BarChart3 size={16} /><span style={{ padding: '6px 4px' }}>{totals.warehouses} warehouses</span></div></div>
    <div className="metrics-grid">
      <Metric label="Stock on hand" value={num(totals.units)} note={`${num(totals.warehouses)} warehouses`} sub="units" icon={Warehouse} />
      <Metric label="Inventory value" value={money(totals.value)} note={`${num(totals.belowMin)} below minimum`} sub="at cost" icon={TrendingUp} />
      <Metric label="Stock at risk" value={num(needReview)} note={`${num(counts.out || 0)} out of stock`} sub="pairs to review" icon={AlertTriangle} />
      <Metric label="Suggested orders" value={money(replenishment?.totalOrderValue || 0)} note={`${num(replenishment?.itemsToOrder || 0)} lines`} sub={`${num(replenishment?.totalUnits || 0)} units`} icon={ClipboardList} />
    </div>
    <div className="main-grid">
      <section className="panel inventory-panel"><div className="panel-head"><div><h3>Stock health</h3><p>Product and warehouse pairs closest to running out</p></div><button className="text-btn" onClick={() => setPage('inventory')}>View all items <ArrowUpRight size={15} /></button></div>
        <div className="stock-summary"><div><span className="dot danger-bg" /><b>{num((counts.out || 0) + (counts.critical || 0))}</b><small>Out or critical</small></div><div><span className="dot warning-bg" /><b>{num(counts.high || 0)}</b><small>High risk</small></div><div><span className="dot info-bg" /><b>{num(counts.no_sales || 0)}</b><small>No recent sale</small></div></div>
        <RiskTable rows={riskRows.slice(0, 4)} /></section>
      <section className="panel ai-panel"><div className="ai-heading"><div className="ai-symbol"><Sparkles size={19} /></div><div><h3>Wasel signals</h3><p>Read from the imported data</p></div><span className="ai-label">LIVE</span></div>
        <div className="insight critical"><div className="insight-icon"><AlertTriangle size={17} /></div><div><b>{riskRows[0] ? `${riskRows[0].productName} may run out` : 'No stockout risk found'}</b><p>{riskRows[0] ? `${riskRows[0].warehouseName} holds ${num(riskRows[0].onHand)} units, about ${num(riskRows[0].daysOfCover, 1)} days at the recent sales rate, against a ${riskRows[0].leadTimeDays}-day lead time.` : 'Every stocked pair covers its lead time.'}</p><small>{riskRows[0] ? `${riskRows[0].sku} · ${(RISK[riskRows[0].risk] || RISK.ok).label}` : ''}</small></div></div>
        <div className="insight opportunity"><div className="insight-icon"><TrendingUp size={17} /></div><div><b>{replRows[0] ? `Order ${num(replRows[0].recommendedQty)} units of ${replRows[0].productName}` : 'Nothing to order'}</b><p>{replRows[0] ? `${replRows[0].warehouseName} would reach ${replenishment?.targetCoverDays || 30} days of cover; the line is worth ${money(replRows[0].orderValue)}.` : 'Stock covers the target cover days.'}</p><small>{replRows[0] ? `${replRows[0].sku} · ${(PRIORITY[replRows[0].priority] || PRIORITY.plan).label}` : ''}</small></div></div>
        <button className="ai-button" onClick={() => setPage('insights')}>Explore insights <ArrowUpRight size={16} /></button><div className="ai-disclaimer">Figures are calculated by SQL from the imported snapshot and sales file. The assistant explains them; connect a model key for written analysis.</div></section>
    </div>
    <section className="panel orders-panel"><div className="panel-head"><div><h3>Replenishment suggestions</h3><p>What to order, how much, and what it costs</p></div><button className="text-btn" onClick={() => setPage('orders')}>View all lines <ArrowUpRight size={15} /></button></div><ReplenTable rows={replRows.slice(0, 3)} /><div style={{ padding: '0 18px 16px', display: 'flex', justifyContent: 'flex-end' }}><button className="secondary-btn" onClick={() => downloadCsv(`/api/replenishment/export?days=${DAYS}`, token, 'wasel-replenishment.csv')}>Download review CSV</button></div></section>
  </StatusBlock>;

  const Orders = () => <StatusBlock loading={loading} error={error} onRetry={reload}>
    <section className="panel full-panel"><div className="panel-head"><div><h3>Replenishment</h3><p>Suggested quantities at {replenishment?.targetCoverDays || 30} days of target cover. Review the CSV, then approve the order outside the app.</p></div><div style={{ display: 'flex', gap: '8px' }}><button className="secondary-btn" onClick={() => downloadCsv(`/api/replenishment/export?days=${DAYS}`, token, 'wasel-replenishment.csv')}><Download size={15} /> Review CSV</button><button className="primary-btn" onClick={reload}><RefreshCw size={15} /> Refresh</button></div></div>
    <div className="filter-row"><span className="results-count">{num(replenishment?.itemsToOrder)} lines · {num(replenishment?.totalUnits)} units · {money(replenishment?.totalOrderValue)}</span></div>
    <ReplenTable rows={replRows} /></section>
  </StatusBlock>;

  const SlowMoving = () => <StatusBlock loading={loading} error={error} onRetry={reload}>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot" /> Live from PostgreSQL <span className="sample-tag">Snapshot {asOf}</span></div><h2>Slow-moving stock</h2><p>Stock that is not selling, and the money tied up in it. Slow means more than {slow?.slowCoverDays || 180} days of cover at the recent sales rate.</p></div><button className="secondary-btn" onClick={() => downloadCsv(`/api/slow-moving/export?days=${DAYS}`, token, 'wasel-slow-moving.csv')}><Download size={15} /> Review CSV</button></div>
    <div className="metrics-grid">
      <Metric label="No sale in window" value={num(slow?.countsByStatus?.no_sales || 0)} note={`${DAYS}-day window`} sub="pairs" icon={Clock3} />
      <Metric label="Slow" value={num(slow?.countsByStatus?.slow || 0)} note={`over ${slow?.slowCoverDays || 180} days cover`} sub="pairs" icon={Package} />
      <Metric label="On watch" value={num(slow?.countsByStatus?.watch || 0)} note="approaching the limit" sub="pairs" icon={AlertTriangle} />
      <Metric label="Capital tied up" value={money(slow?.valueInSlowItems || 0)} note="no-sale and slow pairs" sub="at cost" icon={Wallet} />
    </div>
    <section className="panel full-panel"><div className="panel-head"><div><h3>What is not moving</h3><p>Largest holdings first. {num(slow?.pairsWithStock || 0)} pairs have stock on the snapshot date.</p></div><button className="primary-btn" onClick={reload}><RefreshCw size={15} /> Refresh</button></div><SlowTable rows={slowRows} windowDays={slow?.windowDays || DAYS} /></section>
    <p className="rule-note">{slow?.rule || ''}</p>
  </StatusBlock>;

  const ExcessStock = () => <StatusBlock loading={loading} error={error} onRetry={reload}>
    <div className="welcome-row"><div><div className="eyebrow"><span className="live-dot" /> Live from PostgreSQL <span className="sample-tag">Snapshot {asOf}</span></div><h2>Excess stock</h2><p>Stock beyond what the sales rate justifies: the units above {excess?.targetCoverDays || 90} days of cover, and what they cost.</p></div><button className="secondary-btn" onClick={() => downloadCsv(`/api/excess-stock/export?days=${DAYS}`, token, 'wasel-excess-stock.csv')}><Download size={15} /> Review CSV</button></div>
    <div className="metrics-grid">
      <Metric label="Pairs over target" value={num(excess?.pairsOverTarget || 0)} note={`above ${excess?.targetCoverDays || 90} days cover`} sub="pairs" icon={Package} />
      <Metric label="Severe" value={num(excess?.countsByStatus?.severe || 0)} note="over 3x target cover" sub="pairs" icon={AlertTriangle} />
      <Metric label="Excess units" value={num(excess?.totalExcessUnits || 0)} note="beyond the sales rate" sub="units" icon={Boxes} />
      <Metric label="Excess value" value={money(excess?.totalExcessValue || 0)} note="capital on the shelf" sub="at cost" icon={Wallet} />
    </div>
    <section className="panel full-panel"><div className="panel-head"><div><h3>Where stock is piled up</h3><p>Largest excess value first. Pairs that sold nothing are in Slow moving.</p></div><button className="primary-btn" onClick={reload}><RefreshCw size={15} /> Refresh</button></div><ExcessTable rows={excessRows} /></section>
    <p className="rule-note">{excess?.rule || ''}</p>
  </StatusBlock>;

  const body = page === 'overview' ? <Overview />
    : page === 'inventory' ? <InventoryPage token={token} onUnauthorized={onUnauthorized} query={query} canManage={canManage} />
    : page === 'warehouses' ? <WarehousesPage token={token} onUnauthorized={onUnauthorized} canManage={canManage} />
    : page === 'team' ? <TeamPage token={token} onUnauthorized={onUnauthorized} session={session} />
    : page === 'audit' ? <AuditPage token={token} onUnauthorized={onUnauthorized} />
    : page === 'documents' ? <DocumentsPage token={token} onUnauthorized={onUnauthorized} />
    : page === 'orders' ? <Orders />
    : page === 'slow' ? <SlowMoving />
    : page === 'excess' ? <ExcessStock />
    : page === 'import' ? <ImportPage token={token} onUnauthorized={onUnauthorized} onImported={reload} />
    : <AssistantPage token={token} onUnauthorized={onUnauthorized} />;

  return <div className="app-shell">
    <Sidebar page={page} setPage={setPage} mobileOpen={mobileOpen} setMobileOpen={setMobileOpen} alerts={needReview} session={session} onSignOut={signOut} />
    {mobileOpen && <div className="scrim" onClick={() => setMobileOpen(false)} />}
    <main className="main-content">
      <Header title={titles[page] || 'Overview'} query={query} setQuery={setQuery} showAlerts={showAlerts} setShowAlerts={setShowAlerts} setMobileOpen={setMobileOpen} alertCount={alerts.length} alerts={alerts} />
      <div className="content">{body}<footer>© 2026 Wasel · Distribution Intelligence Platform <span>Reads the PostgreSQL database</span></footer></div>
    </main>
  </div>;
}

createRoot(document.getElementById('root')).render(<App />);
