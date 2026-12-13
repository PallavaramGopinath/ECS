// Recurring deposit practice calculator for help/deposits.html.
// Mirrors Utility/EcsRdCreateCalculator (rate pick, maturity date and amount), EcsRdReceiptAppropriator.Compute and
// PenalCurrent (instalments due, RD pending, penal), EcsRdRefundCalculator.Compute (refund interest and payable) and
// EcsRdLoanCalculator.Totals (borrowing power), with the same rounding and message wording.
// Runs entirely in the page: nothing is saved or sent.
(() => {
  const form = document.getElementById('rd-calc');
  if (!form) return;

  const SAMPLE = { inst: 1000, period: '24', value: '2026-01-05', asof: '2026-06-18', received: 3000, r1: 8, r2: 9, r3: 10, penal: 2, fc: 2, elig: 85 };
  const REFUND = { ...SAMPLE, asof: '2027-06-25', received: 18000 };
  const $ = id => document.getElementById('rc-' + id);
  const fields = Object.keys(SAMPLE);

  // C# Math.Round(x, 0, MidpointRounding.AwayFromZero) on a decimal: trim binary noise first so x.5 rounds up.
  const roundAway = x => Math.sign(x) * Math.round(Number(Math.abs(x).toFixed(6)));
  const r2 = x => Math.sign(x) * Math.round(Number((Math.abs(x) * 100).toFixed(6))) / 100;
  const rupees = x => '₹' + x.toLocaleString('en-IN', { maximumFractionDigits: 2 });
  const pct = x => x.toLocaleString('en-IN', { maximumFractionDigits: 2 }) + '%';
  const num = id => { const v = $(id).valueAsNumber; return Number.isFinite(v) ? v : 0; };
  const optional = id => { const v = $(id).valueAsNumber; return Number.isFinite(v) ? v : null; };

  // Dates as UTC midnights, so no time zone or daylight saving shift can move a day.
  const pad = n => String(n).padStart(2, '0');
  const parse = s => { const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(s || ''); return m ? new Date(Date.UTC(+m[1], +m[2] - 1, +m[3])) : null; };
  const fmt = d => `${pad(d.getUTCDate())}-${pad(d.getUTCMonth() + 1)}-${d.getUTCFullYear()}`;
  const daysIn = (y, m) => new Date(Date.UTC(y, m + 1, 0)).getUTCDate();
  const addDays = (d, n) => new Date(d.getTime() + n * 86400000);
  const addMonths = (d, n) => {            // .NET DateTime.AddMonths: keep the day, clamp to the month's length
    const t = d.getUTCMonth() + n, y = d.getUTCFullYear() + Math.floor(t / 12), m = ((t % 12) + 12) % 12;
    return new Date(Date.UTC(y, m, Math.min(d.getUTCDate(), daysIn(y, m))));
  };
  const addMonthsKeepEnd = (d, n) =>       // EcsRdReceiptAppropriator.AddMonthsKeepEnd
    d.getUTCDate() === daysIn(d.getUTCFullYear(), d.getUTCMonth()) ? addDays(addMonths(addDays(d, 1), n), -1) : addMonths(d, n);
  const monthsBetween = (a, b) => (b.getUTCFullYear() - a.getUTCFullYear()) * 12 + b.getUTCMonth() - a.getUTCMonth();
  const completedMonths = (v, r) => {      // EcsRdRefundCalculator.CompletedMonths
    let m = Math.max(0, monthsBetween(v, r));
    while (m > 0 && addMonthsKeepEnd(v, m) > r) m--;
    return m;
  };

  const maturityInterest = (d, months, roi) => {
    let interest = 0;
    for (let i = 1; i <= months; i++) interest += roundAway(d * i * roi / 1200);
    return interest;
  };
  const penalCurrent = (due, paid, d, rate) => {
    if (rate <= 0 || d <= 0) return 0;
    let sum = 0;
    for (let t = paid + 1; t <= due - 1; t++) sum += (t - paid) * d * rate / 100;
    return roundAway(sum);
  };

  const outputs = ['roi', 'matdate', 'matamt', 'due', 'pending', 'adv', 'pi', 'total', 'basis', 'n', 'applied', 'int', 'pded', 'pay', 'bp'];
  const set = (id, text) => { $('o-' + id).textContent = text; };
  const verdict = (kind, html) => { const v = $('verdict'); v.className = 'verdict' + (kind ? ' ' + kind : ''); v.innerHTML = `<p>${html}</p>`; };
  const clear = () => { outputs.forEach(id => set(id, '—')); $('o-matint').textContent = ''; };

  const calculate = () => {
    clear();
    const d = Math.trunc(num('inst')), period = Number($('period').value);
    const value = parse($('value').value), asOn = parse($('asof').value), received = r2(num('received'));
    const rates = [optional('r1'), optional('r2'), optional('r3')];
    const penalRate = num('penal'), fc = num('fc'), elig = num('elig');
    const band = n => (n >= 1 && n <= 12 ? rates[0] : n >= 13 && n <= 24 ? rates[1] : n >= 25 && n <= 36 ? rates[2] : null);

    if (d <= 0) return verdict('fail', '<strong>Instalment amount is missing.</strong>');
    if (!value || !asOn) return verdict('fail', '<strong>Enter the value date and the as-on date.</strong>');
    if (asOn < value) return verdict('fail', '<strong>The as-on date is before the value date.</strong> Choose a date on or after the RD started.');
    if (received < 0) return verdict('fail', '<strong>Received so far cannot be negative.</strong>');

    // Opening (EcsRdCreateCalculator.Recompute)
    const roi = band(period);
    if (roi === null || roi <= 0)
      return verdict('fail', `<strong>Rate of interest is not defined for Recurring Deposit for ${period} months.</strong> This period would not be offered.`);
    const maturityDate = addMonthsKeepEnd(value, period);
    const interestAtMaturity = maturityInterest(d, period, roi);
    const maturityAmount = d * period + interestAtMaturity;
    set('roi', pct(roi));
    set('matdate', fmt(maturityDate));
    set('matamt', rupees(maturityAmount));
    $('o-matint').textContent = `(interest ${rupees(interestAtMaturity)})`;

    // Dues (EcsRdReceiptAppropriator.Compute; no penal booked earlier)
    const matured = maturityDate <= asOn;
    const due = Math.min(Math.max(matured ? period : monthsBetween(value, asOn) + 1, 0), period);
    const paid = Math.floor(received / d + 1e-9);
    const pending = r2(Math.max(0, due * d - received));
    const advance = r2(Math.max(0, received - due * d));
    const penal = penalCurrent(due, paid, d, penalRate);
    set('due', `${due} / ${paid}`);
    set('pending', rupees(pending));
    set('adv', rupees(advance));
    set('pi', rupees(penal));
    set('total', rupees(r2(pending + penal)));

    // Refund (EcsRdRefundCalculator.Compute)
    const fullyPaid = received >= d * period - 0.005;
    let n, applied = 0, interest = 0, block = null;
    if (matured && fullyPaid) {
      n = period;
      applied = roi;
      interest = r2(Math.max(0, maturityAmount - received));
      set('basis', 'Matured');
      set('n', `${n} (whole period)`);
      set('applied', pct(applied));
    } else {
      const months = completedMonths(value, asOn);
      n = Math.max(0, matured ? Math.min(paid, period) : Math.min(paid, months, period));
      set('basis', matured ? 'Matured, instalments short' : 'Premature');
      set('n', matured ? `${n} (instalments paid)` : `${n} (paid ${paid}, months ${months})`);
      if (n > 0) {
        const bandRoi = band(n);
        if (bandRoi === null) {
          block = `Rate of interest is not defined for the scheme for ${n} months`;
        } else {
          const deduction = matured ? 0 : fc;
          applied = Math.max(0, bandRoi - deduction);
          interest = roundAway(d * n * (n + 1) * applied / 2400);
          set('applied', deduction > 0 ? `${pct(bandRoi)} − ${pct(deduction)} = ${pct(applied)}` : pct(applied));
        }
      } else {
        set('applied', pct(0));
      }
    }
    const payable = r2(received + interest - penal);
    if (!block) {
      set('int', rupees(interest));
      set('pded', penal > 0 ? '− ' + rupees(penal) : rupees(0));
      set('pay', rupees(payable));
    }

    // Loan on RD (EcsRdLoanCalculator.Totals, one RD)
    const borrowing = roundAway(received * elig / 100);
    set('bp', received > 0 ? `${rupees(borrowing)} (${pct(elig)})` : rupees(0));

    // Summary
    const on = `On ${fmt(asOn)}`;
    const refundText = block
      ? `A refund would be refused: <em>"${block}"</em>.`
      : payable < -0.005
        ? `A refund would be refused: <em>"Penal on RD No … exceeds the amount payable"</em>.`
        : payable <= 0.005
          ? 'A refund would be refused: <em>"Refund amount is nil"</em>.'
          : `A refund that day would pay <strong>${rupees(payable)}</strong>.`;
    if (received > d * period + 0.005)
      return verdict('fail', `<strong>Received is more than the RD can take</strong> (${period} × ${rupees(d)} = ${rupees(d * period)}). The application never accepts more than that.`);
    // Only this month's instalment unpaid: due, but not late (the current month is grace).
    const overdue = penal > 0 || (matured ? pending > 0.005 : (due - 1) * d - received > 0.005);
    if (pending > 0 && !overdue)
      return verdict('pass', `<strong>Nothing overdue.</strong> ${on}, this month's instalment (${rupees(pending)}) is due; the member has until the end of the month. ${refundText}`);
    if (pending + penal > 0)
      return verdict('fail', `<strong>In arrears.</strong> ${on}, ${due} instalments are due and ${paid} received. To bring the RD up to date the member pays <strong>${rupees(r2(pending + penal))}</strong> (instalments ${rupees(pending)} + penal ${rupees(penal)}). ${refundText}`);
    return verdict('pass', `<strong>Up to date.</strong> ${on}, ${due} instalments are due and ${paid} received${advance > 0 ? `, ${rupees(advance)} of it in advance` : ''}. ${refundText}`);
  };

  const load = values => { fields.forEach(f => { $(f).value = values[f]; }); calculate(); };
  form.addEventListener('input', calculate);
  form.addEventListener('change', calculate);
  form.addEventListener('submit', e => e.preventDefault());
  $('reset').addEventListener('click', () => load(SAMPLE));
  $('refund').addEventListener('click', () => load(REFUND));
  calculate();
})();
