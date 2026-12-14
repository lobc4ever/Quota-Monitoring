(() => {
  if (location.origin !== 'https://platform.deepseek.com' || location.pathname.replace(/\/$/, '') !== '/usage') return null;
  const result = {paid: [], gift: []};
  for (const card of document.querySelectorAll('[data-usage-layout-card]')) {
    const row = card.querySelector('[data-usage-layout-row]');
    const title = row?.firstElementChild?.textContent.trim().toLowerCase();
    const kind = ['充值余额', 'topped-up balance'].includes(title) ? 'paid'
      : ['赠送余额', 'granted balance'].includes(title) ? 'gift' : null;
    if (!kind) continue;
    const values = card.querySelectorAll('[data-usage-layout-font="value"]');
    if (!values.length || result[kind].length) return null;
    for (const node of values) {
      const unit = node.parentElement?.querySelector('[data-usage-layout-font="unit"]')?.textContent.trim();
      const amount = node.textContent.trim();
      if (!['CNY', 'USD'].includes(unit) || !/^[<−-]?\s*[¥￥$]?\s*\d[\d.,\s]*$/.test(amount) || amount.length > 48) return null;
      result[kind].push({unit, amount});
    }
  }
  return result.paid.length ? result : null;
})()
