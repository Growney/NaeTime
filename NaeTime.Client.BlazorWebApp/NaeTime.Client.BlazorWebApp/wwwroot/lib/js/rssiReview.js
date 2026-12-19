// Reviewing stored RSSI against detections.
// Uses the same Smoothie chart (and line style) as the live RSSI charts in charts.js, but renders it at a chosen time rather than
// streaming, then draws the detections over it. A review holds one or more charts, each showing one or more timers' lines (one
// chart per timer, or every timer stacked on one chart); they share one view so they scroll and zoom together. Drag to scroll,
// use the wheel to zoom (shift + wheel to scroll), click a detection to pick it, click anywhere else to pick that time on the
// timer whose line is nearest. Picks and view changes are passed back to .NET.
window.rssiReview = (function () {
    'use strict';

    // As addRssiLine in charts.js, so the review looks like the live charts. Stacked lines aren't filled, so they don't hide
    // each other.
    var lineWidth = 2;
    // The highest RSSI a node reports (ushort.MaxValue): the top of every chart. Each timer's line is scaled so its own top (see
    // addChart) is drawn there, so a timer whose readings run over a smaller range (a LapRF) fills the chart too.
    var maxRssi = 65535;
    // A LapRF's readings have no fixed top (they depend on its gain), so its line is fitted to its readings and threshold: with
    // this much room above the highest, up to a round number (a step times a power of ten), and never below the minimum.
    var minFittedTop = 1000;
    var fittedHeadroom = 1.1;
    var roundSteps = [1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10];
    var lineFill = 'rgba(0,0,0,0.17)';
    var colours = {
        valid: '#4caf50',
        invalid: '#f44336',
        pending: '#ffb300',
        cursor: 'rgba(255,255,255,0.55)',
        text: '#ffffff',
        labelBackground: 'rgba(0,0,0,0.6)',
        grid: 'rgba(255,255,255,0.07)',
        // A race's span when reviewing practice.
        raceRegion: 'rgba(33,150,243,0.13)',
        raceEdge: '#2196f3',
        // Outside the race when reviewing a race.
        outsideRegion: 'rgba(0,0,0,0.38)',
        outsideEdge: 'rgba(255,255,255,0.45)',
        // A timer's pass detection levels, as the lane tuner shows them. Stacked, each timer's are drawn in its own colour and
        // told apart by their dashes.
        empty: '#9e9e9e',
        floor: '#1e88e5',
        entry: '#66bb6a',
        exit: '#ef5350',
        peakAccepted: '#66bb6a',
        peakRejected: '#ff7043'
    };
    // Dashes for each level, so they can be told apart in any colour.
    var levelDashes = { empty: [1, 3], floor: [], entry: [8, 4], exit: [3, 3] };
    // A level line breaks where the timer didn't report for this long, rather than joining across the gap.
    var levelGapMs = 2000;
    // Index of each value in a level point: [time, empty, floor, entry, exit, activity, flags, noise, movement, typical].
    var level = { empty: 1, floor: 2, entry: 3, exit: 4, activity: 5, flags: 6, noise: 7, movement: 8, typical: 9 };
    // What a timer thinks is on the lane, as a strip along the bottom of the chart: nothing for empty.
    var activityColours = [null, 'rgba(41,182,246,0.85)', 'rgba(253,216,53,0.9)', 'rgba(102,187,106,0.95)'];
    var activityNames = ['No drone', 'Drone on', 'Flying', 'Over gate'];
    var verdictNames = ['Pass', 'Too small', 'Below typical', 'Too long'];
    var activityStripHeight = 4;
    // More rejected peaks than this in view and they are drawn without labels, which could not be read at that density anyway.
    var maxPeakLabels = 30;
    var minMillisPerPixel = 0.5;
    var maxMillisPerPixel = 5000;
    // Time grid steps, picked so lines are at least ~90px apart.
    var gridSteps = [50, 100, 200, 500, 1000, 2000, 5000, 10000, 15000, 30000, 60000, 120000, 300000, 600000, 1800000];
    // How close (px) a click needs to be to a detection to pick it.
    var pickDistance = 8;

    function pad(number, width) {
        var text = String(number);
        while (text.length < width) {
            text = '0' + text;
        }
        return text;
    }

    function formatTime(ms, withMillis) {
        var date = new Date(ms);
        var text = pad(date.getHours(), 2) + ':' + pad(date.getMinutes(), 2) + ':' + pad(date.getSeconds(), 2);
        return withMillis ? text + '.' + pad(date.getMilliseconds(), 3) : text;
    }

    // A clock that counts from when it started (hardware or software time), in ms, as h:mm:ss(.fff).
    function formatElapsed(ms, withMillis) {
        var total = Math.max(0, Math.round(ms));
        var millis = total % 1000;
        var seconds = Math.floor(total / 1000);
        var text = Math.floor(seconds / 3600) + ':' + pad(Math.floor(seconds / 60) % 60, 2) + ':' + pad(seconds % 60, 2);
        return withMillis ? text + '.' + pad(millis, 3) : text;
    }

    // The clock a chart's grid is labelled by: its timer's own, or with several timers stacked on it the wall clock, which every
    // timer's clock is lined up with.
    function chartClock(entry) {
        return entry.lines.length === 1 ? entry.lines[0].clock : { mode: 'utc', segments: [] };
    }

    // The clock segment covering chart time t (or the nearest); null when placed by UTC.
    function segmentAt(clock, t) {
        var segments = clock.segments;
        if (clock.mode === 'utc' || segments.length === 0) {
            return null;
        }
        var best = segments[0], bestDistance = Infinity;
        for (var i = 0; i < segments.length; i++) {
            var s = segments[i];
            var distance = t < s.start ? s.start - t : t > s.end ? t - s.end : 0;
            if (distance < bestDistance) {
                best = s;
                bestDistance = distance;
            }
        }
        return best;
    }

    // Chart time t as the clock reads it.
    function formatClock(clock, t, withMillis) {
        var segment = segmentAt(clock, t);
        return segment ? formatElapsed(t - segment.offset, withMillis) : formatTime(t, withMillis);
    }

    // Index of the first point at or after time t.
    function lowerBound(data, t) {
        var low = 0, high = data.length;
        while (low < high) {
            var mid = (low + high) >> 1;
            if (data[mid][0] < t) {
                low = mid + 1;
            } else {
                high = mid;
            }
        }
        return low;
    }

    function nearestValue(data, t) {
        if (data.length === 0) {
            return null;
        }
        var index = lowerBound(data, t);
        if (index >= data.length) {
            return data[data.length - 1];
        }
        if (index > 0 && t - data[index - 1][0] < data[index][0] - t) {
            return data[index - 1];
        }
        return data[index];
    }

    function width(review) {
        var first = review.charts.values().next().value;
        return first ? Math.max(1, first.canvas.offsetWidth) : 1;
    }

    // Live: the time on the server's clock now, less the delay readings take to arrive, so they're in hand before they scroll
    // into view (as the live RSSI charts do).
    function liveNow(review) {
        return Date.now() + review.live.offset - review.live.delay;
    }

    // The end of what can be shown: live, the range runs on to now.
    function rangeEnd(review) {
        return review.live ? Math.max(review.end, liveNow(review)) : review.end;
    }

    function clampView(review) {
        review.millisPerPixel = Math.min(maxMillisPerPixel, Math.max(minMillisPerPixel, review.millisPerPixel));
        // Keep the middle of the view within the stored range so the readings can't be scrolled out of sight.
        var end = rangeEnd(review);
        if (end > review.start) {
            var halfSpan = width(review) * review.millisPerPixel / 2;
            var centre = review.viewEnd - halfSpan;
            centre = Math.min(end, Math.max(review.start, centre));
            review.viewEnd = centre + halfSpan;
        }
    }

    // Whether the view follows now, telling .NET when that changes (for the pause / play button).
    function setFollowingState(review, following) {
        following = !!following;
        if (review.following === following) {
            return;
        }
        review.following = following;
        if (!review.disposed) {
            review.dotNet.invokeMethodAsync('OnFollowingChanged', following);
        }
    }

    // Live and playing, the view is pinned to now: only pausing (setFollowing) frees it to be scrolled, and scrolling never
    // pauses or plays.
    function isPinned(review) {
        return !!review.live && review.following;
    }

    // While following live, every frame moves the view on to now, so the lines slide in smoothly.
    function liveTick(review) {
        review.liveFrame = 0;
        if (review.disposed || !review.live) {
            return;
        }
        if (review.following) {
            var now = liveNow(review);
            review.end = Math.max(review.end, now);
            review.viewEnd = now;
            if (review.frame) {
                cancelAnimationFrame(review.frame);
                review.frame = 0;
            }
            renderAll(review);
        }
        review.liveFrame = requestAnimationFrame(function () { liveTick(review); });
    }

    function gridStep(millisPerPixel) {
        for (var i = 0; i < gridSteps.length; i++) {
            if (gridSteps[i] / millisPerPixel >= 90) {
                return gridSteps[i];
            }
        }
        return gridSteps[gridSteps.length - 1];
    }

    function scheduleRender(review) {
        // Following live, the next frame draws anyway
        if (review.frame || (review.live && review.following && review.liveFrame)) {
            return;
        }
        review.frame = requestAnimationFrame(function () {
            review.frame = 0;
            renderAll(review);
        });
    }

    function renderAll(review) {
        if (review.disposed) {
            return;
        }
        review.charts.forEach(function (entry) {
            render(review, entry);
        });
        notifyView(review);
    }

    function render(review, entry) {
        var chart = entry.chart;
        var chartWidth = Math.max(1, entry.canvas.offsetWidth);
        var millisPerPixel = review.millisPerPixel;

        // The time grid and its labels are drawn over the chart (see drawGrid), in the chart's own clock.
        chart.options.millisPerPixel = millisPerPixel;
        chart.options.grid.millisPerLine = 0;

        // Smoothie throws away points that scroll off the left of the chart, so give it just the visible points each time.
        var from = review.viewEnd - chartWidth * millisPerPixel;
        // Each line is scaled to its own top here, rather than when its readings arrive, so it can be refitted without them.
        entry.lines.forEach(function (line) {
            var first = Math.max(0, lowerBound(line.data, from) - 1);
            var last = Math.min(line.data.length, lowerBound(line.data, review.viewEnd) + 1);
            var visible = line.data.slice(first, last);
            if (line.top !== maxRssi) {
                var scale = maxRssi / line.top;
                for (var i = 0; i < visible.length; i++) {
                    visible[i] = [visible[i][0], visible[i][1] * scale];
                }
            }
            line.series.data = visible;
        });

        // Smoothie skips a render at the same time as the last one; the detections may have changed so always draw.
        chart.lastChartTimestamp = null;
        chart.render(entry.canvas, review.viewEnd);
        drawOverlay(review, entry);
    }

    // The chart's right edge time, as Smoothie drew it (it rounds to whole pixels).
    function edgeTime(entry) {
        return entry.chart.lastChartTimestamp;
    }

    function timeToX(review, entry, t) {
        return entry.chart.clientWidth - (edgeTime(entry) - t) / review.millisPerPixel;
    }

    function xToTime(review, entry, x) {
        return edgeTime(entry) - (entry.chart.clientWidth - x) * review.millisPerPixel;
    }

    // Where a timer's reading (or level) is drawn on the chart, as Smoothie scaled it, after scaling it to the timer's top.
    function valueToY(entry, line, value) {
        var chart = entry.chart;
        if (!chart.currentValueRange) {
            return chart.clientHeight / 2;
        }
        return chart.clientHeight * (1 - (value * maxRssi / line.top - chart.currentVisMinValue) / chart.currentValueRange);
    }

    // The top for a fitted line that has to show the value (see minFittedTop).
    function fittedTop(value) {
        var needed = value * fittedHeadroom;
        if (!(needed > minFittedTop)) {
            return minFittedTop;
        }
        var magnitude = Math.pow(10, Math.floor(Math.log10(needed)));
        for (var i = 0; i < roundSteps.length; i++) {
            if (roundSteps[i] * magnitude >= needed) {
                return roundSteps[i] * magnitude;
            }
        }
        return 10 * magnitude;
    }

    // Fits a line without a fixed top to everything it holds, which lowers it again once its highest readings are trimmed away.
    function fitTop(line) {
        if (line.fixedTop !== null) {
            return;
        }
        var highest = line.threshold || 0;
        for (var i = 0; i < line.data.length; i++) {
            if (line.data[i][1] > highest) {
                highest = line.data[i][1];
            }
        }
        line.top = fittedTop(highest);
    }

    // As readings arrive a fitted line's top only grows, so the line doesn't jump about.
    function growTop(line, value) {
        if (line.fixedTop === null && value * fittedHeadroom > line.top) {
            line.top = fittedTop(value);
        }
    }

    // The chart's top label: what reading its top is. Stacked, the timers' tops can differ, so any that aren't the usual are
    // named.
    function topLabel(entry) {
        var counts = new Map();
        var usual = entry.lines[0].top;
        entry.lines.forEach(function (line) {
            counts.set(line.top, (counts.get(line.top) || 0) + 1);
            if (counts.get(line.top) > counts.get(usual)) {
                usual = line.top;
            }
        });
        return [String(Math.round(usual))].concat(entry.lines
            .filter(function (line) { return line.top !== usual; })
            .map(function (line) { return line.name + ' ' + Math.round(line.top); }))
            .join(' · ');
    }

    // A label on a dark backing; a swatch, when given, marks the timer it's about.
    function drawLabel(context, text, x, y, colour, chartWidth, swatch) {
        var swatchWidth = swatch ? 9 : 0;
        var textWidth = context.measureText(text).width;
        var boxWidth = textWidth + 6 + swatchWidth;
        var left = Math.min(Math.max(0, x + 3), chartWidth - boxWidth);
        context.fillStyle = colours.labelBackground;
        context.fillRect(left, y, boxWidth, 15);
        if (swatch) {
            context.fillStyle = swatch;
            context.fillRect(left + 3, y + 3, 6, 9);
        }
        context.fillStyle = colour;
        context.fillText(text, left + 3 + swatchWidth, y + 11);
    }

    function lineOf(entry, timerId) {
        for (var i = 0; i < entry.lines.length; i++) {
            if (entry.lines[i].timerId === timerId) {
                return entry.lines[i];
            }
        }
        return null;
    }

    // Grid lines at round times of the chart's clock, labelled along the bottom. With a clock that restarted part way through,
    // each segment is gridded by its own readings.
    // Room kept along the bottom of the chart for the timers' activity strips.
    function stripSpace(review, entry) {
        if (!review.showLevels) {
            return 0;
        }
        var count = entry.lines.filter(function (line) { return line.levels.length > 0; }).length;
        return count * activityStripHeight;
    }

    // Where a level point stops holding: at the next point, or where the timer stopped reporting (a gap, or the end of the data).
    function levelEnd(review, line, index) {
        var point = line.levels[index];
        var next = index + 1 < line.levels.length ? line.levels[index + 1] : null;
        if (next && next[0] - point[0] <= levelGapMs) {
            return next[0];
        }
        var lastReading = line.data.length > 0 ? line.data[line.data.length - 1][0] : point[0];
        // The latest holds until the latest reading (as it does live), but not across a gap
        return Math.max(point[0], Math.min(point[0] + levelGapMs, next ? point[0] : lastReading));
    }

    // Each timer's detection levels as step lines (each value holds until the next), its activity as a strip along the bottom, and
    // the peaks it found: passes as a ring at the peak, rejected peaks as a cross with why.
    function drawLevels(review, entry, context, chartWidth, chartHeight) {
        var stacked = entry.lines.length > 1;
        var from = xToTime(review, entry, 0);
        var to = xToTime(review, entry, chartWidth);
        var stripIndex = 0;

        entry.lines.forEach(function (line) {
            if (line.levels.length === 0) {
                return;
            }
            var first = Math.max(0, lowerBound(line.levels, from) - 1);
            var last = Math.min(line.levels.length, lowerBound(line.levels, to) + 1);

            ['empty', 'floor', 'entry', 'exit'].forEach(function (name) {
                var index = level[name];
                context.strokeStyle = stacked ? line.colour : colours[name];
                context.globalAlpha = name === 'empty' ? 0.7 : 0.9;
                context.lineWidth = name === 'entry' || name === 'exit' ? 1.5 : 1;
                context.setLineDash(levelDashes[name]);
                context.beginPath();
                var drawing = false;
                for (var i = first; i < last; i++) {
                    var point = line.levels[i];
                    var value = point[index];
                    // Automatic exit levels only exist during a pass
                    if (value <= 0) {
                        drawing = false;
                        continue;
                    }
                    var next = i + 1 < line.levels.length ? line.levels[i + 1] : null;
                    var x = timeToX(review, entry, point[0]);
                    var endX = timeToX(review, entry, levelEnd(review, line, i));
                    var y = Math.round(valueToY(entry, line, value)) + 0.5;
                    if (drawing) {
                        context.lineTo(x, y);
                    } else {
                        context.moveTo(x, y);
                        drawing = true;
                    }
                    context.lineTo(endX, y);
                    if (!next || next[0] - point[0] > levelGapMs) {
                        drawing = false;
                    }
                }
                context.stroke();
            });
            context.setLineDash([]);
            context.globalAlpha = 1;

            // Activity strip
            var stripY = chartHeight - activityStripHeight * (stripIndex + 1);
            for (var j = first; j < last; j++) {
                var colour = activityColours[line.levels[j][level.activity]];
                if (!colour) {
                    continue;
                }
                var left = timeToX(review, entry, line.levels[j][0]);
                var right = Math.max(left + 1, timeToX(review, entry, levelEnd(review, line, j)));
                context.fillStyle = colour;
                context.fillRect(left, stripY, right - left, activityStripHeight - 1);
            }
            stripIndex++;
        });

        // A timer that detects passes at a fixed threshold (a LapRF) has it across the chart, drawn as an entry level.
        entry.lines.forEach(function (line) {
            if (line.threshold === null) {
                return;
            }
            var y = Math.round(valueToY(entry, line, line.threshold)) + 0.5;
            context.strokeStyle = stacked ? line.colour : colours.entry;
            context.globalAlpha = 0.9;
            context.lineWidth = 1.5;
            context.setLineDash(levelDashes.entry);
            context.beginPath();
            context.moveTo(0, y);
            context.lineTo(chartWidth, y);
            context.stroke();
            context.setLineDash([]);
            context.globalAlpha = 1;
            drawLabel(context, 'Threshold ' + Math.round(line.threshold), 0, y >= 17 ? y - 17 : y + 2, colours.entry, chartWidth, stacked ? line.colour : null);
        });

        // Peaks, over the levels. Drawn every frame while live, so only the ones in view are looked at; and when there are more
        // rejected ones in view than can be read anyway (a timer seeing false peaks, zoomed out), they're drawn without their
        // labels, which were most of the time a frame took.
        var margin = 20 * review.millisPerPixel;
        var rejectedInView = 0;
        entry.lines.forEach(function (line) {
            var end = peakLowerBound(line.peaks, to + margin);
            for (var i = peakLowerBound(line.peaks, from - margin); i < end; i++) {
                if (line.peaks[i].verdict !== 0) {
                    rejectedInView++;
                }
            }
        });
        var labelPeaks = rejectedInView <= maxPeakLabels;
        var labelRow = 0;
        entry.lines.forEach(function (line) {
            var end = peakLowerBound(line.peaks, to + margin);
            for (var i = peakLowerBound(line.peaks, from - margin); i < end; i++) {
                var peak = line.peaks[i];
                var x = timeToX(review, entry, peak.time);
                var y = valueToY(entry, line, peak.peak);
                var accepted = peak.verdict === 0;
                context.strokeStyle = accepted ? colours.peakAccepted : colours.peakRejected;
                context.lineWidth = 2;
                context.beginPath();
                if (accepted) {
                    context.arc(x, y, 5, 0, Math.PI * 2);
                } else {
                    context.moveTo(x - 5, y - 5);
                    context.lineTo(x + 5, y + 5);
                    context.moveTo(x + 5, y - 5);
                    context.lineTo(x - 5, y + 5);
                }
                context.stroke();
                if (!accepted && labelPeaks) {
                    // Why it wasn't counted, and how it compared with a typical pass
                    var text = (stacked ? line.name + ' · ' : '') + verdictNames[peak.verdict] +
                        (peak.typical > 0 ? ' · ' + Math.round(peak.height * 100 / peak.typical) + '% of typical' : ' · ' + peak.height);
                    drawLabel(context, text, x, Math.max(52, y - 26 - (labelRow % 2) * 16), colours.peakRejected, chartWidth, stacked ? line.colour : null);
                    labelRow++;
                }
            }
        });
        if (!labelPeaks) {
            drawLabel(context, rejectedInView + ' rejected peaks in view: zoom in to see why', 0, 34, colours.peakRejected, chartWidth, null);
        }
    }

    // The first of a line's peaks (kept in time order) at or after t.
    function peakLowerBound(peaks, t) {
        var low = 0, high = peaks.length;
        while (low < high) {
            var mid = (low + high) >> 1;
            if (peaks[mid].time < t) {
                low = mid + 1;
            } else {
                high = mid;
            }
        }
        return low;
    }

    function byTime(a, b) {
        return a.time - b.time;
    }

    // A timer's detection levels at time t, as a line of text: what it thinks is on the lane, and its levels.
    function describeLevels(line, t, full) {
        var point = nearestValue(line.levels, t);
        if (!point || Math.abs(point[0] - t) > levelGapMs) {
            return null;
        }
        var text = activityNames[point[level.activity]] || '';
        if (point[level.flags] & 1) {
            text += ' (learning)';
        }
        if (!full) {
            return text;
        }
        text += ' · floor ' + point[level.floor] + ' · entry ' + point[level.entry] + (point[level.exit] > 0 ? ' · exit ' + point[level.exit] : '') +
            ' · empty ' + point[level.empty] + ' · movement ' + point[level.movement] + (point[level.typical] > 0 ? ' · typical ' + point[level.typical] : '');
        return text;
    }

    function appendLevelPoints(line, times, empty, floor, entry, exit, activity, flags, noise, movement, typical) {
        for (var i = 0; i < times.length; i++) {
            var point = [times[i], empty[i], floor[i], entry[i], exit[i], activity[i], flags[i], noise[i], movement[i], typical[i]];
            var last = line.levels.length > 0 ? line.levels[line.levels.length - 1][0] : -Infinity;
            if (times[i] >= last) {
                line.levels.push(point);
            } else {
                line.levels.splice(lowerBound(line.levels, times[i]), 0, point);
            }
        }
    }

    function drawGrid(review, entry, context, chartWidth, chartHeight) {
        var labelY = chartHeight - 3 - stripSpace(review, entry);
        var step = gridStep(review.millisPerPixel);
        var from = xToTime(review, entry, 0);
        var to = xToTime(review, entry, chartWidth);
        var clock = chartClock(entry);
        var spans = clock.mode === 'utc' || clock.segments.length === 0
            ? [{ start: from, end: to, offset: 0 }]
            : clock.segments;
        var labelsUntil = -Infinity;

        context.strokeStyle = colours.grid;
        context.lineWidth = 1;
        context.fillStyle = 'rgba(255,255,255,0.75)';
        spans.forEach(function (span) {
            var start = Math.max(from, span.start);
            var end = Math.min(to, span.end);
            if (end < start) {
                return;
            }
            for (var c = Math.ceil((start - span.offset) / step) * step; c + span.offset <= end; c += step) {
                var x = Math.round(timeToX(review, entry, c + span.offset)) + 0.5;
                context.beginPath();
                context.moveTo(x, 0);
                context.lineTo(x, chartHeight);
                context.stroke();
                var text = span.offset === 0 && clock.mode === 'utc' ? formatTime(c, step < 1000) : formatElapsed(c, step < 1000);
                if (x + 3 > labelsUntil) {
                    context.fillText(text, x + 3, labelY);
                    labelsUntil = x + 3 + context.measureText(text).width + 8;
                }
            }
        });
    }

    function drawOverlay(review, entry) {
        var context = entry.canvas.getContext('2d');
        var chartWidth = entry.chart.clientWidth;
        var chartHeight = entry.chart.clientHeight;
        context.save();
        context.font = '11px Roboto, sans-serif';

        drawGrid(review, entry, context, chartWidth, chartHeight);

        var stacked = entry.lines.length > 1;
        var missing = entry.lines.filter(function (line) { return line.data.length === 0; });
        if (missing.length === entry.lines.length) {
            context.fillStyle = 'rgba(255,255,255,0.6)';
            context.fillText(stacked ? 'No readings stored for these timers in this period' : 'No readings stored for this timer in this period', 8, chartHeight / 2);
        } else if (missing.length > 0) {
            context.fillStyle = 'rgba(255,255,255,0.6)';
            context.fillText('No readings stored in this period for ' + missing.map(function (line) { return line.name; }).join(', '), 8, chartHeight / 2);
        }

        // Shaded spans, such as a race when reviewing practice, with a line at each end that's in view.
        review.regions.forEach(function (region) {
            var isRace = region.kind === 'race';
            var startX = timeToX(review, entry, region.start);
            var endX = region.end === null ? Infinity : timeToX(review, entry, region.end);
            var left = Math.max(0, startX);
            var right = Math.min(chartWidth, endX);
            if (right <= left) {
                return;
            }
            context.fillStyle = isRace ? colours.raceRegion : colours.outsideRegion;
            context.fillRect(left, 0, right - left, chartHeight);
            context.strokeStyle = isRace ? colours.raceEdge : colours.outsideEdge;
            context.lineWidth = 1;
            [startX, endX].forEach(function (edgeX) {
                if (edgeX >= 0 && edgeX <= chartWidth) {
                    context.beginPath();
                    context.moveTo(edgeX, 0);
                    context.lineTo(edgeX, chartHeight);
                    context.stroke();
                }
            });
            if (region.label) {
                drawLabel(context, region.label, left, 52, isRace ? colours.raceEdge : colours.text, chartWidth);
            }
        });

        if (review.showLevels) {
            drawLevels(review, entry, context, chartWidth, chartHeight);
        }

        var labelRow = 0;
        entry.detections.forEach(function (detection) {
            var x = timeToX(review, entry, detection.time);
            if (x < -50 || x > chartWidth + 50) {
                return;
            }
            var selected = detection.id === review.selectedId;
            var colour = detection.isValid ? colours.valid : colours.invalid;
            context.strokeStyle = colour;
            context.lineWidth = selected ? 4 : 2;
            context.setLineDash(detection.isValid ? [] : [6, 4]);
            context.beginPath();
            context.moveTo(x, 0);
            context.lineTo(x, chartHeight);
            context.stroke();
            context.setLineDash([]);
            // Stagger labels so detections close together stay readable. Stacked, each is marked with the timer it's on.
            var detectionLine = stacked ? lineOf(entry, detection.timerId) : null;
            var labelText = (detection.isValid ? '' : '✕ ') + (detectionLine ? detectionLine.name + ' · ' : '') + detection.label;
            drawLabel(context, labelText, x, 2 + (labelRow % 3) * 16, colour, chartWidth, detectionLine ? detectionLine.colour : null);
            labelRow++;
        });

        var pendingLine = review.pending ? lineOf(entry, review.pending.timerId) : null;
        if (pendingLine) {
            var pendingX = timeToX(review, entry, review.pending.time);
            context.strokeStyle = colours.pending;
            context.lineWidth = 2;
            context.setLineDash([3, 3]);
            context.beginPath();
            context.moveTo(pendingX, 0);
            context.lineTo(pendingX, chartHeight);
            context.stroke();
            context.setLineDash([]);
            drawLabel(context, stacked ? '+ new detection on ' + pendingLine.name : '+ new detection', pendingX, chartHeight - 34,
                colours.pending, chartWidth, stacked ? pendingLine.colour : null);
        }

        // The cursor is shown across every chart, with each timer's reading at that time.
        if (review.hoverTime !== null) {
            var hoverX = timeToX(review, entry, review.hoverTime);
            context.strokeStyle = colours.cursor;
            context.lineWidth = 1;
            context.beginPath();
            context.moveTo(hoverX, 0);
            context.lineTo(hoverX, chartHeight);
            context.stroke();
            if (stacked) {
                // The time, with each timer's reading listed above it and marked on its line.
                drawLabel(context, formatClock(chartClock(entry), review.hoverTime, true), hoverX, chartHeight - 52, colours.text, chartWidth);
                entry.lines.forEach(function (line, index) {
                    var reading = nearestValue(line.data, review.hoverTime);
                    var labelY = chartHeight - 52 - 16 * (entry.lines.length - index);
                    var activity = review.showLevels ? describeLevels(line, review.hoverTime, false) : null;
                    drawLabel(context, line.name + '  ' + (reading ? Math.round(reading[1]) : '–') + (activity ? '  ' + activity : ''), hoverX, labelY, colours.text, chartWidth, line.colour);
                    if (reading) {
                        context.fillStyle = line.colour;
                        context.strokeStyle = '#000000';
                        context.lineWidth = 2;
                        context.beginPath();
                        context.arc(timeToX(review, entry, reading[0]), valueToY(entry, line, reading[1]), 4, 0, Math.PI * 2);
                        context.stroke();
                        context.fill();
                    }
                });
            } else {
                var line = entry.lines[0];
                var nearest = nearestValue(line.data, review.hoverTime);
                var text = formatClock(line.clock, review.hoverTime, true) + (nearest ? '  ' + Math.round(nearest[1]) : '');
                drawLabel(context, text, hoverX, chartHeight - 52, colours.text, chartWidth);
                var levels = review.showLevels ? describeLevels(line, review.hoverTime, true) : null;
                if (levels) {
                    drawLabel(context, levels, hoverX, chartHeight - 36, colours.text, chartWidth);
                }
            }
        }

        context.restore();
    }

    // Tells .NET what's in view, at most every 100ms while scrolling (every 500ms while following live, as it moves every frame).
    function notifyView(review) {
        var viewStart = review.viewEnd - width(review) * review.millisPerPixel;
        if (viewStart === review.notifiedStart && review.viewEnd === review.notifiedEnd) {
            return;
        }
        review.notifiedStart = viewStart;
        review.notifiedEnd = review.viewEnd;
        if (review.notifyTimer) {
            return;
        }
        review.notifyTimer = setTimeout(function () {
            review.notifyTimer = 0;
            if (!review.disposed) {
                review.dotNet.invokeMethodAsync('OnViewChanged', review.notifiedStart, review.notifiedEnd);
            }
        }, review.live && review.following ? 500 : 100);
    }

    // The timer a click at (x, y) is for: the only one on the chart, or stacked, the one whose line is drawn nearest the click.
    function lineAt(review, entry, x, y) {
        if (entry.lines.length === 1) {
            return entry.lines[0];
        }
        var t = xToTime(review, entry, x);
        var best = null, bestDistance = Infinity;
        entry.lines.forEach(function (line) {
            var reading = nearestValue(line.data, t);
            var distance = reading ? Math.abs(valueToY(entry, line, reading[1]) - y) : Infinity;
            if (distance < bestDistance) {
                best = line;
                bestDistance = distance;
            }
        });
        return best || entry.lines[0];
    }

    function pick(review, entry, x, y) {
        var best = null;
        var bestDistance = pickDistance;
        entry.detections.forEach(function (detection) {
            var distance = Math.abs(timeToX(review, entry, detection.time) - x);
            if (distance <= bestDistance) {
                best = detection;
                bestDistance = distance;
            }
        });
        // A peak the timer found but didn't count: pick its time, to add a detection there.
        var bestPeak = null, bestPeakLine = null;
        if (!best && review.showLevels) {
            var bestPeakDistance = pickDistance;
            entry.lines.forEach(function (line) {
                line.peaks.forEach(function (peak) {
                    var distance = Math.hypot(timeToX(review, entry, peak.time) - x, valueToY(entry, line, peak.peak) - y);
                    if (peak.verdict !== 0 && distance <= bestPeakDistance) {
                        bestPeak = peak;
                        bestPeakLine = line;
                        bestPeakDistance = distance;
                    }
                });
            });
        }
        if (best) {
            review.dotNet.invokeMethodAsync('OnDetectionClicked', best.id);
        } else if (bestPeak) {
            review.dotNet.invokeMethodAsync('OnTimeClicked', bestPeakLine.timerId, bestPeak.time);
        } else {
            review.dotNet.invokeMethodAsync('OnTimeClicked', lineAt(review, entry, x, y).timerId, xToTime(review, entry, x));
        }
    }

    function listen(review, entry) {
        var canvas = entry.canvas;
        var drag = null;

        entry.listeners = {
            pointerdown: function (e) {
                if (e.button !== 0) {
                    return;
                }
                canvas.setPointerCapture(e.pointerId);
                drag = { x: e.offsetX, viewEnd: review.viewEnd, moved: false };
            },
            pointermove: function (e) {
                if (drag) {
                    var dx = e.offsetX - drag.x;
                    if (Math.abs(dx) > 3) {
                        drag.moved = true;
                    }
                    if (drag.moved) {
                        if (isPinned(review)) {
                            // Playing, the view stays at now; should it be paused mid drag, the drag carries on from here
                            drag.x = e.offsetX;
                            drag.viewEnd = review.viewEnd;
                        } else {
                            review.viewEnd = drag.viewEnd - dx * review.millisPerPixel;
                            clampView(review);
                        }
                    }
                }
                review.hoverTime = xToTime(review, entry, e.offsetX);
                scheduleRender(review);
            },
            pointerup: function (e) {
                if (drag && !drag.moved) {
                    pick(review, entry, e.offsetX, e.offsetY);
                }
                drag = null;
            },
            pointercancel: function () {
                drag = null;
            },
            pointerleave: function () {
                if (!drag) {
                    review.hoverTime = null;
                    scheduleRender(review);
                }
            },
            wheel: function (e) {
                e.preventDefault();
                var delta = e.deltaMode === 1 ? e.deltaY * 30 : e.deltaY;
                if (e.shiftKey || Math.abs(e.deltaX) > Math.abs(e.deltaY)) {
                    // Playing, the view stays at now
                    if (!isPinned(review)) {
                        var panDelta = Math.abs(e.deltaX) > Math.abs(e.deltaY) ? e.deltaX : delta;
                        review.viewEnd += panDelta * review.millisPerPixel;
                        clampView(review);
                    }
                } else {
                    // Zoom about the time under the cursor.
                    var t = xToTime(review, entry, e.offsetX);
                    review.millisPerPixel *= Math.exp(delta * 0.0015);
                    clampView(review);
                    review.viewEnd = t + (entry.chart.clientWidth - e.offsetX) * review.millisPerPixel;
                }
                clampView(review);
                review.hoverTime = xToTime(review, entry, e.offsetX);
                scheduleRender(review);
            }
        };

        Object.keys(entry.listeners).forEach(function (name) {
            canvas.addEventListener(name, entry.listeners[name], name === 'wheel' ? { passive: false } : undefined);
        });
    }

    return {
        create: function (dotNet) {
            var review = {
                dotNet: dotNet,
                // The charts, and each timer's line on them, by timer id.
                charts: new Map(),
                lines: new Map(),
                start: 0,
                end: 0,
                viewEnd: Date.now(),
                millisPerPixel: 20,
                selectedId: null,
                pending: null,
                regions: [],
                hoverTime: null,
                frame: 0,
                notifyTimer: 0,
                notifiedStart: null,
                notifiedEnd: null,
                showLevels: true,
                // Live: { offset (server clock less this browser's, ms), delay (ms) }; null when only reviewing.
                live: null,
                following: false,
                liveFrame: 0,
                disposed: false
            };
            review.resizeObserver = new ResizeObserver(function () {
                scheduleRender(review);
            });
            return review;
        },

        // A chart showing the timers given ({ id, name, colour, maxValue }): one for a chart per timer, or several stacked on it.
        // maxValue is the reading at the top of the timer's line, or null to fit it to the readings (see minFittedTop).
        addChart: function (review, canvas, timers) {
            timers = (timers || []).filter(function (timer) { return !review.lines.has(timer.id); });
            if (timers.length === 0) {
                return;
            }
            var entry;
            var chart = new SmoothieChart({
                millisPerPixel: review.millisPerPixel,
                responsive: true,
                // Every chart covers the whole RSSI range (a ushort), and each line is scaled to it, so they all read alike and
                // nodes' charts don't rescale as readings arrive.
                minValue: 0,
                maxValue: maxRssi,
                scaleSmoothing: 1,
                grid: { fillStyle: 'transparent', strokeStyle: colours.grid, verticalSections: 0, borderVisible: false },
                labels: { fillStyle: colours.text, fontSize: 11 },
                yMaxFormatter: function () { return topLabel(entry); },
                yMinFormatter: function () { return '0'; },
                horizontalLines: []
            });
            // Smoothie normally gets its canvas from streamTo, which would start it streaming live.
            chart.canvas = canvas;
            entry = { canvas: canvas, chart: chart, lines: [], detections: [] };
            var fill = timers.length === 1 ? lineFill : undefined;
            timers.forEach(function (timer) {
                var series = new TimeSeries();
                chart.addTimeSeries(series, { lineWidth: lineWidth, strokeStyle: timer.colour, fillStyle: fill });
                var fixedTop = typeof timer.maxValue === 'number' && timer.maxValue > 0 ? timer.maxValue : null;
                var line = {
                    timerId: timer.id,
                    name: timer.name,
                    colour: timer.colour,
                    entry: entry,
                    series: series,
                    data: [],
                    // The reading drawn at the top of the chart: fixed, or null to fit it (see fitTop).
                    fixedTop: fixedTop,
                    top: fixedTop || minFittedTop,
                    clock: { mode: 'utc', segments: [] },
                    // Pass detection levels ([time, empty, floor, entry, exit, activity, flags, noise, movement, typical]) and
                    // peaks ({ time, verdict, peak, floor, typical, height, durationMs }), for timers that report them.
                    levels: [],
                    peaks: [],
                    // The fixed level a timer detects passes at instead (a LapRF's threshold), if it has one.
                    threshold: null
                };
                entry.lines.push(line);
                review.lines.set(timer.id, line);
            });
            review.charts.set(timers[0].id, entry);
            listen(review, entry);
            review.resizeObserver.observe(canvas);
            scheduleRender(review);
        },

        // Readings for one timer: times (ms since the epoch) and values, in time order.
        setReadings: function (review, timerId, times, values) {
            var line = review.lines.get(timerId);
            if (!line) {
                return;
            }
            var data = new Array(times.length);
            for (var i = 0; i < times.length; i++) {
                data[i] = [times[i], values[i]];
            }
            line.data = data;
            fitTop(line);
            scheduleRender(review);
        },

        // Readings that have just arrived for one timer, after the ones it has (times and values, in time order).
        appendReadings: function (review, timerId, times, values) {
            var line = review.lines.get(timerId);
            if (!line || times.length === 0) {
                return;
            }
            var highest = 0;
            for (var i = 0; i < times.length; i++) {
                highest = Math.max(highest, values[i]);
                var point = [times[i], values[i]];
                var last = line.data.length > 0 ? line.data[line.data.length - 1][0] : -Infinity;
                if (times[i] >= last) {
                    line.data.push(point);
                } else {
                    // Placed by another clock a reading can land just before the last; keep them in time order.
                    line.data.splice(lowerBound(line.data, times[i]), 0, point);
                }
                // Labelled by the timer's clock, the latest run of it reaches to the new reading, so the grid carries on under it
                // (a new run of the clock comes with setClock)
                var segments = line.clock.segments;
                if (line.clock.mode === 'hardware' && segments.length > 0) {
                    var latest = segments.reduce(function (a, b) { return b.end > a.end ? b : a; });
                    if (times[i] > latest.end && times[i] >= latest.start) {
                        latest.end = times[i];
                    }
                }
            }
            growTop(line, highest);
            scheduleRender(review);
        },

        // One timer's pass detection levels, replacing any it had: parallel arrays, in time order.
        setLevels: function (review, timerId, times, empty, floor, entry, exit, activity, flags, noise, movement, typical) {
            var line = review.lines.get(timerId);
            if (!line) {
                return;
            }
            line.levels = [];
            appendLevelPoints(line, times, empty, floor, entry, exit, activity, flags, noise, movement, typical);
            scheduleRender(review);
        },

        // Pass detection levels that have just arrived for one timer, as setLevels.
        appendLevels: function (review, timerId, times, empty, floor, entry, exit, activity, flags, noise, movement, typical) {
            var line = review.lines.get(timerId);
            if (!line || times.length === 0) {
                return;
            }
            appendLevelPoints(line, times, empty, floor, entry, exit, activity, flags, noise, movement, typical);
            scheduleRender(review);
        },

        // One timer's peaks, replacing any it had: { time, verdict (0 pass, 1 too small, 2 below typical, 3 too long), peak,
        // floor, typical, height, durationMs }.
        setPeaks: function (review, timerId, peaks) {
            var line = review.lines.get(timerId);
            if (!line) {
                return;
            }
            // In time order, so the ones in view can be found quickly
            line.peaks = (peaks || []).slice().sort(byTime);
            scheduleRender(review);
        },

        addPeaks: function (review, timerId, peaks) {
            var line = review.lines.get(timerId);
            if (!line || !peaks || peaks.length === 0) {
                return;
            }
            // Kept in time order; new peaks are nearly always the latest, so this is usually just an append
            for (var i = 0; i < peaks.length; i++) {
                var peak = peaks[i];
                if (line.peaks.length === 0 || peak.time >= line.peaks[line.peaks.length - 1].time) {
                    line.peaks.push(peak);
                } else {
                    line.peaks.splice(peakLowerBound(line.peaks, peak.time), 0, peak);
                }
            }
            scheduleRender(review);
        },

        // Drops everything before the time, such as what's fallen out of a rolling buffer.
        trimBefore: function (review, time) {
            review.lines.forEach(function (line) {
                var count = lowerBound(line.data, time);
                if (count > 0) {
                    line.data.splice(0, count);
                    fitTop(line);
                }
                var levelCount = lowerBound(line.levels, time);
                if (levelCount > 0) {
                    line.levels.splice(0, levelCount);
                }
                line.peaks = line.peaks.filter(function (peak) { return peak.time >= time; });
            });
            scheduleRender(review);
        },

        // The fixed level a timer detects passes at (a LapRF's threshold), drawn with the detection levels; null for none.
        setThreshold: function (review, timerId, threshold) {
            var line = review.lines.get(timerId);
            if (!line) {
                return;
            }
            line.threshold = typeof threshold === 'number' && threshold > 0 ? threshold : null;
            fitTop(line);
            scheduleRender(review);
        },

        // Whether the detection levels, activity strips and peaks are drawn.
        setShowLevels: function (review, show) {
            review.showLevels = !!show;
            scheduleRender(review);
        },

        // Every detection to mark: { id, timerId, time (ms since the epoch), isValid, label }.
        setDetections: function (review, detections) {
            review.charts.forEach(function (entry) {
                entry.detections = [];
            });
            detections.forEach(function (detection) {
                var line = review.lines.get(detection.timerId);
                if (line) {
                    line.entry.detections.push(detection);
                }
            });
            scheduleRender(review);
        },

        // Live: the view scrolls on with the server's clock every frame (as the live RSSI charts do) while it's at now, so what
        // arrives slides into view. serverOffset is the server's clock less this browser's (ms); delay is how far behind now to
        // show (ms), so readings have arrived before they come into view.
        // Going live it plays (follows now) unless follow is false, starting paused.
        setLive: function (review, live, serverOffset, delay, follow) {
            if (!live) {
                review.live = null;
                setFollowingState(review, false);
                if (review.liveFrame) {
                    cancelAnimationFrame(review.liveFrame);
                    review.liveFrame = 0;
                }
                scheduleRender(review);
                return;
            }
            // Going live follows now; a new clock offset while live leaves the view where the user put it
            var wasLive = !!review.live;
            review.live = { offset: serverOffset || 0, delay: delay || 0 };
            if (!wasLive) {
                setFollowingState(review, follow !== false);
            }
            if (!review.liveFrame) {
                review.liveFrame = requestAnimationFrame(function () { liveTick(review); });
            }
        },

        // Live: pause scrolling on with now (the view stays where it is, and what arrives is still added), or play, jumping to
        // now at the same zoom and following it again.
        setFollowing: function (review, follow) {
            if (!review.live) {
                return;
            }
            if (follow) {
                review.viewEnd = liveNow(review);
                review.end = Math.max(review.end, review.viewEnd);
            }
            setFollowingState(review, follow);
            scheduleRender(review);
        },

        // The stored range the view is kept within. While the end of the range is in view it's followed as the range grows, so
        // live readings scroll into view; scrolled back to look at something, the view stays put.
        setRange: function (review, start, end) {
            if (review.live) {
                // Live, the end runs on with now by itself
                review.start = start;
                review.end = Math.max(end, review.end);
                clampView(review);
                scheduleRender(review);
                return;
            }
            var following = review.end > review.start && review.end <= review.viewEnd + review.millisPerPixel * 2;
            var grownBy = end - review.end;
            review.start = start;
            review.end = end;
            if (following && grownBy > 0) {
                review.viewEnd += grownBy;
            }
            clampView(review);
            scheduleRender(review);
        },

        showRange: function (review, start, end) {
            review.millisPerPixel = Math.max(minMillisPerPixel, (end - start) / width(review));
            // Playing, the span is shown up to now (the next frame moves it there)
            review.viewEnd = end;
            clampView(review);
            scheduleRender(review);
        },

        // Playing, the view stays at now, so this does nothing until paused.
        centreOn: function (review, time) {
            if (isPinned(review)) {
                return;
            }
            review.viewEnd = time + width(review) * review.millisPerPixel / 2;
            clampView(review);
            scheduleRender(review);
        },

        zoom: function (review, factor) {
            var halfSpan = width(review) * review.millisPerPixel / 2;
            var centre = review.viewEnd - halfSpan;
            review.millisPerPixel *= factor;
            clampView(review);
            review.viewEnd = centre + width(review) * review.millisPerPixel / 2;
            clampView(review);
            scheduleRender(review);
        },

        // How a timer's chart is labelled: mode 'utc' (wall clock), or 'hardware' with the segments of the timer's clock,
        // { start, end, offset } in chart time, where the clock reads chart time less the offset.
        setClock: function (review, timerId, mode, segments) {
            var line = review.lines.get(timerId);
            if (!line) {
                return;
            }
            line.clock = { mode: mode, segments: segments || [] };
            scheduleRender(review);
        },

        // Shaded spans: { start, end (null while open ended), label, kind: 'race' | 'outside' }, times in ms since the epoch.
        setRegions: function (review, regions) {
            review.regions = regions || [];
            scheduleRender(review);
        },

        setSelected: function (review, detectionId) {
            review.selectedId = detectionId;
            scheduleRender(review);
        },

        setPending: function (review, timerId, time) {
            review.pending = timerId ? { timerId: timerId, time: time } : null;
            scheduleRender(review);
        },

        dispose: function (review) {
            review.disposed = true;
            if (review.frame) {
                cancelAnimationFrame(review.frame);
            }
            if (review.liveFrame) {
                cancelAnimationFrame(review.liveFrame);
            }
            if (review.notifyTimer) {
                clearTimeout(review.notifyTimer);
            }
            review.resizeObserver.disconnect();
            review.charts.forEach(function (entry) {
                Object.keys(entry.listeners).forEach(function (name) {
                    entry.canvas.removeEventListener(name, entry.listeners[name]);
                });
            });
            review.charts.clear();
            review.lines.clear();
        }
    };
})();
