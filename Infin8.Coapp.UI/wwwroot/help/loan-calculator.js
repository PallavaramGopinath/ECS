// Loan eligibility practice calculator for help/loans.html.
// Mirrors LoanEligibilityHandler.Calculate and Utility/EcsLoanInstalment.Calculate (same rounding and
// message wording). Runs entirely in the page: nothing is saved or sent.
(() => {
  const form = document.getElementById('loan-calc');
  if (!form) return;

  const SAMPLE = { gross: 48000, total: 21000, society: 9000, service: 138, loan: 400000, period: 80, roi: 11, type: '1', deposit: 1500, existing: 1000, adopt: true };
  const FAILING = { ...SAMPLE, total: 35000 };
  const $ = id => document.getElementById(id);
  const fields = ['gross', 'total', 'society', 'service', 'loan', 'period', 'roi', 'type', 'deposit', 'existing'];

  // C# Math.Round(x, 0, MidpointRounding.AwayFromZero)
  const roundAway = x => Math.sign(x) * Math.round(Math.abs(x));
  const rupees = x => '₹' + Math.round(x).toLocaleString('en-IN');
  const n2 = x => x.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  const num = id => { const v = $('lc-' + id).valueAsNumber; return Number.isFinite(v) ? v : 0; };

  const instalment = (amount, period, roi, type) => {
    if (amount <= 0 || period <= 0) return 0;
    if (type === 2) {
      if (roi <= 0) return 0;
      const r = roi / 100 / 12;
      return roundAway((r + r / (Math.pow(1 + r, period) - 1)) * amount);
    }
    return roundAway(amount / period);
  };

  const badge = (id, kind, text) => {
    const el = $(id);
    el.className = 'badge ' + kind;
    el.textContent = text;
  };

  const calculate = () => {
    const gross = num('gross'), total = num('total'), society = num('society');
    const loan = num('loan'), period = Math.trunc(num('period')), roi = num('roi');
    const type = Number($('lc-type').value), deposit = num('deposit'), existing = num('existing');
    const serviceRaw = $('lc-service').value.trim();
    const service = serviceRaw === '' ? null : Math.trunc(num('service'));
    const adopt = $('lc-adopt').checked;

    const inst = instalment(loan, period, roi, type);
    const interest = type === 2 ? 0 : roundAway(loan * roi / 1200);
    const demand = inst + interest + deposit;
    const burden = demand + existing;
    const other = total - society;
    const net = gross - demand - existing - other;
    const fifty = roundAway(gross * 0.5);
    const quarter = roundAway(gross * 0.25);

    $('lc-o-inst').textContent = rupees(inst);
    $('lc-o-int').textContent = type === 2 ? '₹0 (in EMI)' : rupees(interest);
    $('lc-o-dep').textContent = rupees(deposit);
    $('lc-o-demand').textContent = rupees(demand);
    $('lc-o-burden').textContent = rupees(burden);
    $('lc-o-fifty').textContent = rupees(fifty);
    $('lc-o-other').textContent = rupees(other);
    $('lc-o-net').textContent = rupees(net);
    $('lc-o-quarter').textContent = rupees(quarter);
    $('lc-o-25x').textContent = rupees(gross * 25);

    const reasons = [];
    let failsDemand = false, failsNet = false, failsService = false;
    if (adopt) {
      failsDemand = burden > fifty;
      failsNet = quarter > net;
      if (failsDemand) reasons.push(`Demand amount (${n2(burden)}) is greater than 50% of gross pay (${n2(fifty)}).`);
      if (failsNet) reasons.push(`Carry home salary (net pay ${n2(net)}) is less than 25% of gross pay (${n2(quarter)}).`);
      badge('lc-b-fifty', failsDemand ? 'fail' : 'pass', failsDemand ? 'Fail' : 'Pass');
      badge('lc-b-quarter', failsNet ? 'fail' : 'pass', failsNet ? 'Fail' : 'Pass');
    } else {
      badge('lc-b-fifty', 'info', 'Not applied');
      badge('lc-b-quarter', 'info', 'Not applied');
    }
    if (service === null) {
      failsService = true;
      reasons.push("Service in months is not available. Enter the member's date of birth.");
    } else if (service < period) {
      failsService = true;
      reasons.push(`Remaining service (${service} months) is less than the loan period (${period} months).`);
    }
    badge('lc-b-service', failsService ? 'fail' : 'pass', failsService ? 'Fail' : 'Pass');
    $('lc-o-service').textContent = service === null ? 'No service' : `${period} ${failsService ? '>' : '≤'} ${service} months`;

    const eligible = !failsDemand && !failsNet && !failsService;
    if (eligible) reasons.push(`Loan applied amount (${n2(loan)}) is eligible.`);
    if (society > total) reasons.push('Note: society deduction is more than total deductions. Check the salary certificate.');

    const verdict = $('lc-verdict');
    verdict.className = 'verdict ' + (eligible ? 'pass' : 'fail');
    const box = document.createElement('div');
    const head = document.createElement('p');
    const strong = document.createElement('strong');
    strong.textContent = eligible ? 'Eligible' : 'Not eligible';
    head.append(strong);
    box.append(head);
    for (const reason of reasons) {
      const p = document.createElement('p');
      p.textContent = reason;
      box.append(p);
    }
    verdict.replaceChildren(box);
  };

  const load = values => {
    for (const key of fields) $('lc-' + key).value = values[key];
    $('lc-adopt').checked = values.adopt;
    calculate();
  };

  form.addEventListener('input', calculate);
  form.addEventListener('change', calculate);
  form.addEventListener('submit', event => event.preventDefault());
  $('lc-reset').addEventListener('click', () => load(SAMPLE));
  $('lc-fail').addEventListener('click', () => load(FAILING));
  calculate();
})();
