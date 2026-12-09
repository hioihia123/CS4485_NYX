/* NYX V16 anomaly dashboard. No LLM interpretation or recalculated flags. */
(function () {
    'use strict';
    const finite = v => typeof v === 'number' && Number.isFinite(v);
    const fmt = (v, suffix = '') => finite(v) ? v.toFixed(2) + suffix : 'N/A';
    const signed = v => finite(v) ? (v > 0 ? '+' : '') + v.toFixed(2) : 'N/A';
    const count = v => finite(v) && v >= 0 ? String(v) : 'N/A';
    function el(tag, cls, value) {
        const n = document.createElement(tag);
        if (cls) n.className = cls;
        if (value !== undefined) n.textContent = value;
        return n;
    }
    function field(parent, label, value) {
        const row = el('div', 'nyx-ad-field');
        row.append(el('span', 'nyx-ad-label', label), el('strong', '', value));
        parent.append(row);
    }
    function status(c) {
        if (c?.available !== true) return ['unknown', 'Insufficient or unavailable data'];
        if (c.is_anomaly === true) return ['alert', c.direction === 'high' ? 'Unusually high prediction' : c.direction === 'low' ? 'Unusually low prediction' : 'Anomaly flagged'];
        if (c.is_anomaly === false) return ['normal', 'No anomaly flagged'];
        return ['unknown', 'Anomaly status unavailable'];
    }
    function badge(parent, state, label) {
        parent.append(el('p', 'nyx-ad-status nyx-ad-' + state, label));
    }
    function badgeS(parent, state, label) {
        parent.append(el('p', 'nyx-ad-status-big nyx-ad-' + state, label));
    }
    function gauge(parent, c, threshold) {
        if (c?.available !== true || !finite(c.z_score) || !finite(threshold) || threshold <= 0) return;
        const extent = Math.max(4, 2 * threshold, Math.ceil(Math.abs(c.z_score)));
        const pct = v => 50 + 50 * v / extent;
        const box = el('div', 'nyx-ad-gauge');
        box.append(el('p', 'nyx-ad-gauge-title', 'Z-score: ' + signed(c.z_score)));
        const track = el('div', 'nyx-ad-track');
        track.setAttribute('aria-hidden', 'true');
        const center = el('span', 'nyx-ad-center');
        center.style.left = pct(-threshold) + '%';
        center.style.width = (pct(threshold) - pct(-threshold)) + '%';
        const dot = el('span', 'nyx-ad-dot nyx-ad-dot-' + status(c)[0]);
        dot.style.left = pct(c.z_score) + '%';
        track.append(center, dot);
        box.append(track);
        const ticks = el('div', 'nyx-ad-ticks');
        for (const v of [-extent, -threshold, 0, threshold, extent]) {
            const tick = el('span', '', String(Number(v.toFixed(2))));
            tick.style.left = pct(v) + '%';
            ticks.append(tick);
        }
        ticks.setAttribute('aria-hidden', 'true');
	box.append(ticks);
        parent.append(box);
    }
    function comparison(parent, name, c, opts) {
        const panel = el('div', 'nyx-ad-comparison');
        panel.append(el('h4', '', name));
        badge(panel, ...status(c));
        const available = c?.available === true;
        field(panel, 'Baseline', available ? fmt(c.baseline, opts.suffix) : 'N/A');
        field(panel, 'Z-score', available ? signed(c.z_score) : 'N/A');
        field(panel, 'Deviation', available && finite(c.deviation) ? signed(c.deviation) + (opts.suffix ? ' pp' : ' points') : 'N/A');
        if (opts.personal) {
            field(panel, opts.daysLabel, finite(c?.days_used) ? count(c.days_used) + (finite(opts.window) ? ' / ' + opts.window : '') + ' days' : 'N/A');
            if (typeof c?.window_start === 'string' && typeof c?.window_end === 'string') field(panel, 'Window', c.window_start + ' to ' + c.window_end);
            if (!available && finite(opts.minimum)) panel.append(el('p', 'nyx-ad-note', 'At least ' + opts.minimum + ' valid historical days are required.'));
        } else {
            field(panel, 'Population percentile', available && finite(c.percentile) ? c.percentile.toFixed(0) + '%' : 'N/A');
        }
        gauge(panel, c, opts.threshold);
        parent.append(panel);
    }
    function metricCard(root, a, prediction, key, title, suffix, daysLabel) {
        const m = a[key];
        const card = el('article', 'nyx-ad-metric');
        card.append(el('h3', '', title), el('p', 'nyx-ad-value', fmt(m?.predicted_value ?? prediction?.predictions?.[key], suffix)));
        const personal = m?.personal_7day, population = m?.population;
        const available = [personal, population].filter(c => c?.available === true);
        if (m?.is_anomaly === true || available.some(c => c.is_anomaly === true)) badge(card, 'alert', 'Anomaly flagged in at least one comparison');
        else if (!available.length || available.some(c => c.is_anomaly !== false)) badge(card, 'unknown', 'Anomaly status unavailable');
        else if (available.length === 1) badge(card, 'normal', 'No anomaly in available comparison; other comparison unavailable');
        else badge(card, 'normal', 'No anomaly flagged in either comparison');
        const opts = { suffix, daysLabel, threshold: a.threshold, window: a.personal_window_days, minimum: a.personal_min_days };
        comparison(card, 'Personal comparison', personal, { ...opts, personal: true });
        comparison(card, 'Population comparison', population, {...opts, personal:false});
        root.append(card);
    }
    function metricCardSimp(root, a, prediction, key, title, suffix) {
        const m = a[key];
        const card = el('article', 'nyx-ad-metric');
        card.append(el('div', 'hsection-head', title), el('p', 'nyx-score-value', fmt(m?.predicted_value ?? prediction?.predictions?.[key], suffix)));
        const personal = m?.personal_7day, population = m?.population;
        const available = [personal, population].filter(c => c?.available === true);
        if (m?.is_anomaly === true || available.some(c => c.is_anomaly === true)) badgeS(card, 'alert', 'Anomaly flagged in at least one comparison');
        else if (!available.length || available.some(c => c.is_anomaly !== false)) badgeS(card, 'unknown', 'Anomaly status unavailable');
        else if (available.length === 1) {
            if (personal?.available !== true)
                badgeS(card, 'normal', 'Within expected range for the average human being.');
            else if (population?.available !== true)
                badgeS(card, 'normal', 'Within expected personal range.');
        }
        else badgeS(card, 'normal', 'Within expected range for both personal history and the average human.');

        root.append(card);
    }
    function coverage(root, prediction) {
        const s = prediction?.input_summary;
        const section = el('div', 'nyx-ad-coverage');
        section.append(el('h3', '', 'Data availability'));
        if (!s || typeof s !== 'object') {
            section.append(el('p', 'nyx-ad-note', 'Input summary is unavailable.'));
        } else {
            const core = Array.isArray(s.provided_current_core_features) ? new Set(s.provided_current_core_features).size : null;
            const expected = Array.isArray(prediction.selected_inputs?.core_v1_fitbit_inputs) ? new Set(prediction.selected_inputs.core_v1_fitbit_inputs).size : null;
            const grid = el('div', 'nyx-ad-coverage-grid');
            field(grid, 'Current daily core inputs', core === null ? 'N/A' : String(core) + (expected === null ? '' : ' / ' + expected));
            field(grid, 'Hourly records', count(s.current_hourly_records_received));
            field(grid, 'Historical days', count(s.history_days_received));
            field(grid, 'Prior stress surveys', count(s.prior_survey_scores_received));
            field(grid, 'Observed sleep efficiency', s.current_sleep_efficiency_provided === true ? 'Provided' : s.current_sleep_efficiency_provided === false ? 'Unavailable' : 'N/A');
            section.append(grid);
        }
        root.append(section);
    }

    window.renderAnomalySimplified = function (prediction, context = {}) {
        const section = document.getElementById('nyxAnomalySection');
        const root = document.getElementById('nyxAnomalyContent');
        const meta = document.getElementById('nyxAnomalyMeta');
        if (!section || !root || !meta) return;
        root.replaceChildren();
        meta.textContent = ['Last successful prediction', context.source, context.date, prediction?.model_version ? 'Model ' + prediction.model_version : null].filter(Boolean).join(' · ');
        const a = prediction?.anomaly_detection;
        if (!a || typeof a !== 'object') badge(root, 'unknown', 'No structured anomaly results were returned by the prediction service.');
        else {
            const grid = el('div', 'nyx-ad-metric-grid');
            metricCardSimp(grid, a, prediction, 'stress_score', 'Latest Stress Score', ' / 5');
            metricCardSimp(grid, a, prediction, 'sleep_efficiency_next_night', 'Latest Sleep Efficiency', '%');
            root.append(grid);
        }
        //coverage(root, prediction);
        section.hidden = false;
    };

    window.renderAnomalyDetection = function (prediction, context = {}) {
        const section = document.getElementById('nyxAnomalyFull');
        const root = document.getElementById('nyxAnomalyContentFull');
        const meta = document.getElementById('nyxAnomalyMetaFull');
        if (!section || !root || !meta) return;
        root.replaceChildren();
        meta.textContent = ['Last successful prediction', context.source, context.date, prediction?.model_version ? 'Model ' + prediction.model_version : null].filter(Boolean).join(' · ');
        const a = prediction?.anomaly_detection;
        if (!a || typeof a !== 'object') badge(root, 'unknown', 'No structured anomaly results were returned by the prediction service.');
        else {
            const grid = el('div', 'nyx-ad-metric-grid');
            metricCard(grid, a, prediction, 'stress_score', 'Most Recent Stress Prediction', '', 'Historical surveys');
            metricCard(grid, a, prediction, 'sleep_efficiency_next_night', 'Most Recent Sleep Prediction', '%', 'Historical sleep records');
            root.append(grid);
        }
        coverage(root, prediction);
        section.hidden = false;
    };
})();
