/* =============================================================
   App Shell injector — sidebar + topbar, theme + collapse.
   Each page: <body data-page="dashboard" data-crumb="监控录制 / 直播间">
   Content lives in <div id="view"> ... </div>
   ============================================================= */
(function () {
  // ---- inline icon set (lucide-style, 24x24, stroke) ----
  const I = {
    gauge: '<path d="M12 14l4-4M4 14a8 8 0 1116 0"/><circle cx="12" cy="14" r="1"/>',
    home: '<path d="M3 10l9-7 9 7v9a2 2 0 01-2 2H5a2 2 0 01-2-2z"/><path d="M9 21V12h6v9"/>',
    video: '<rect x="2" y="5" width="14" height="14" rx="2"/><path d="M16 9l6-3v12l-6-3"/>',
    refresh: '<path d="M21 12a9 9 0 11-3-6.7L21 8"/><path d="M21 3v5h-5"/>',
    convert: '<path d="M4 7h13l-3-3M20 17H7l3 3"/>',
    upload: '<path d="M12 16V4M6 10l6-6 6 6"/><path d="M4 20h16"/>',
    folder: '<path d="M3 7a2 2 0 012-2h4l2 2h8a2 2 0 012 2v8a2 2 0 01-2 2H5a2 2 0 01-2-2z"/>',
    report: '<path d="M14 3v4a1 1 0 001 1h4"/><path d="M5 3h9l5 5v11a2 2 0 01-2 2H5a2 2 0 01-2-2V5a2 2 0 012-2z"/><path d="M8 13h8M8 17h5"/>',
    logs: '<path d="M4 5h16M4 12h16M4 19h10"/>',
    settings: '<circle cx="12" cy="12" r="3"/><path d="M19 12a7 7 0 00-.1-1l2-1.6-2-3.4-2.4 1a7 7 0 00-1.7-1L14.5 2h-5l-.3 2.4a7 7 0 00-1.7 1l-2.4-1-2 3.4L3 11a7 7 0 000 2l-2 1.6 2 3.4 2.4-1a7 7 0 001.7 1L9.5 22h5l.3-2.4a7 7 0 001.7-1l2.4 1 2-3.4-2-1.6a7 7 0 00.1-1z"/>',
    search: '<circle cx="11" cy="11" r="7"/><path d="M21 21l-4-4"/>',
    bell: '<path d="M18 8a6 6 0 10-12 0c0 7-3 9-3 9h18s-3-2-3-9"/><path d="M13.7 21a2 2 0 01-3.4 0"/>',
    sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M2 12h2M20 12h2M5 5l1.5 1.5M17.5 17.5L19 19M19 5l-1.5 1.5M6.5 17.5L5 19"/>',
    moon: '<path d="M21 12.8A9 9 0 1111.2 3 7 7 0 0021 12.8z"/>',
    menu: '<path d="M3 6h18M3 12h18M3 18h18"/>',
    chevron: '<path d="M9 18l6-6-6-6"/>',
    recovery: '<path d="M12 3a9 9 0 100 18 9 9 0 000-18z"/><path d="M12 7v5l3 2"/>',
  };
  function svg(name, cls) {
    return '<svg class="' + (cls || 'ic') + '" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round">' + (I[name] || '') + '</svg>';
  }

  const NAV = [
    { title: '总览', items: [
      { id: 'dashboard', label: '仪表盘', icon: 'gauge', href: 'index.html' },
    ]},
    { title: '监控录制', items: [
      { id: 'live-rooms', label: '直播间', icon: 'home', href: 'live-rooms.html' },
      { id: 'record-tasks', label: '录制任务', icon: 'video', href: 'record-tasks.html', badge: '3' },
      { id: 'recovery', label: '恢复中心', icon: 'recovery', href: 'recovery.html' },
    ]},
    { title: '媒资归档', items: [
      { id: 'transcode-tasks', label: '转码任务', icon: 'convert', href: 'transcode-tasks.html' },
      { id: 'upload-tasks', label: '上传任务', icon: 'upload', href: 'upload-tasks.html' },
      { id: 'media-browser', label: '文件库', icon: 'folder', href: 'media-browser.html' },
    ]},
    { title: '分析', items: [
      { id: 'daily-reviews', label: '回顾日报', icon: 'report', href: 'daily-reviews.html' },
      { id: 'logs', label: '系统日志', icon: 'logs', href: 'logs.html' },
    ]},
    { title: '系统', items: [
      { id: 'settings', label: '系统设置', icon: 'settings', href: 'settings.html' },
    ]},
  ];

  const page = document.body.dataset.page || 'dashboard';
  const crumb = document.body.dataset.crumb || '';

  // ---- sidebar ----
  let navHtml = '';
  NAV.forEach(g => {
    navHtml += '<div class="nav__group"><div class="nav__title">' + g.title + '</div>';
    g.items.forEach(it => {
      const active = it.id === page ? ' active' : '';
      navHtml += '<a class="nav__item' + active + '" href="' + it.href + '">' +
        svg(it.icon) +
        '<span class="nav__label">' + it.label + '</span>' +
        (it.badge ? '<span class="nav__badge">' + it.badge + '</span>' : '') +
        '</a>';
    });
    navHtml += '</div>';
  });

  const sidebar = document.createElement('aside');
  sidebar.className = 'sidebar';
  const LOGO =
    '<svg width="22" height="22" viewBox="0 0 24 24" fill="none">' +
      '<rect x="1.5" y="6" width="14" height="12" rx="2.4" stroke="#fff" stroke-width="1.8"/>' +
      '<path d="M15.5 10.2 21 7.2c.5-.3 1.1.06 1.1.64v8.32c0 .58-.6.94-1.1.64l-5.5-3" stroke="#fff" stroke-width="1.8" stroke-linejoin="round"/>' +
      '<circle cx="6" cy="12" r="2.6" stroke="#fff" stroke-width="1.6"/>' +
      '<circle cx="11.4" cy="9.2" r="1.5" fill="#ef4444"/>' +
    '</svg>';
  sidebar.innerHTML =
    '<div class="brand">' +
      '<div class="brand__mark">' + LOGO + '</div>' +
      '<div class="brand__copy"><div class="brand__name">Live Recorder</div><div class="brand__sub">直播监控录制平台</div></div>' +
    '</div>' +
    '<nav class="nav">' + navHtml + '</nav>' +
    '<div class="sidebar__foot"><div class="health"><span class="health__dot"></span><span class="health__txt">系统状态正常</span></div></div>';

  // ---- topbar ----
  const crumbHtml = crumb.split('/').map((s, i, a) =>
    (i === a.length - 1 ? '<b>' + s.trim() + '</b>' : '<span>' + s.trim() + '</span>')
  ).join('<span class="sep">/</span>');

  const topbar = document.createElement('header');
  topbar.className = 'topbar';
  topbar.innerHTML =
    '<button class="icon-btn" id="collapseBtn" title="导航菜单">' + svg('menu') + '</button>' +
    '<div class="breadcrumb">' + crumbHtml + '</div>' +
    '<label class="searchbar">' + svg('search') +
      '<input placeholder="搜索直播间、主播、Room ID、录制文件…"><kbd>⌘K</kbd></label>' +
    '<div class="topbar__right">' +
      '<button class="icon-btn" id="themeBtn" title="切换主题">' + svg('moon') + '</button>' +
      '<button class="icon-btn" title="通知">' + svg('bell') + '<span class="dot"></span></button>' +
      '<button class="user-chip"><span class="avatar">管</span>' +
        '<span class="user-chip__copy"><div class="user-chip__name">管理员</div><div class="user-chip__meta">在线</div></span>' +
        svg('chevron') + '</button>' +
    '</div>';

  // ---- assemble ----
  const view = document.getElementById('view');
  const shell = document.createElement('div');
  shell.className = 'app-shell';
  const mainCol = document.createElement('div');
  mainCol.className = 'main-col';
  mainCol.appendChild(topbar);
  if (view) mainCol.appendChild(view);
  shell.appendChild(sidebar);
  shell.appendChild(mainCol);
  document.body.insertBefore(shell, document.body.firstChild);

  // mobile scrim (closes sidebar on tap)
  const scrim = document.createElement('div');
  scrim.className = 'scrim';
  scrim.id = 'mobile-scrim';
  document.body.appendChild(scrim);

  function closeMobileSidebar() { sidebar.classList.remove('mobile-open'); scrim.classList.remove('open'); }

  // ---- interactions ----
  const collapseBtn = document.getElementById('collapseBtn');
  collapseBtn.addEventListener('click', () => {
    if (window.innerWidth <= 768) {
      sidebar.classList.toggle('mobile-open');
      scrim.classList.toggle('open');
    } else {
      sidebar.classList.toggle('collapsed');
    }
  });
  scrim.addEventListener('click', closeMobileSidebar);

  // close mobile sidebar on resize back to desktop
  window.addEventListener('resize', () => { if (window.innerWidth > 768) closeMobileSidebar(); });
  const themeBtn = document.getElementById('themeBtn');
  function applyTheme(t) {
    document.documentElement.dataset.theme = t;
    themeBtn.innerHTML = svg(t === 'dark' ? 'sun' : 'moon');
    try { localStorage.setItem('lr-theme', t); } catch (e) {}
  }
  themeBtn.addEventListener('click', () => applyTheme(document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark'));
  let saved = 'light';
  try { saved = localStorage.getItem('lr-theme') || 'light'; } catch (e) {}
  applyTheme(saved);

  // generic drawer open/close hooks: [data-drawer-open="id"] and .drawer .scrim
  document.addEventListener('click', e => {
    const opener = e.target.closest('[data-drawer-open]');
    if (opener) {
      const d = document.getElementById(opener.dataset.drawerOpen);
      const s = document.getElementById(opener.dataset.drawerOpen + '-scrim');
      if (d) d.classList.add('open');
      if (s) s.classList.add('open');
    }
    const closer = e.target.closest('[data-drawer-close]');
    if (closer) {
      document.querySelectorAll('.drawer.open').forEach(d => d.classList.remove('open'));
      document.querySelectorAll('.scrim.open').forEach(s => s.classList.remove('open'));
    }
  });
})();
