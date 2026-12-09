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
        outsideEdge: 'rgba(255,255,255,0.45)'
    };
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

    function clampView(review) {
        review.millisPerPixel = Math.min(maxMillisPerPixel, Math.max(minMillisPerPixel, review.millisPerPixel));
        // Keep the middle of the view within the stored range so the readings can't be scrolled out of sight.
        if (review.end > review.start) {
            var halfSpan = width(review) * review.millisPerPixel / 2;
            var centre = review.viewEnd - halfSpan;
            centre = Math.min(review.end, Math.max(review.start, centre));
            review.viewEnd = centre + halfSpan;
        }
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
        if (review.frame) {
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
        entry.lines.forEach(function (line) {
            var first = Math.max(0, lowerBound(line.data, from) - 1);
            var last = Math.min(line.data.length, lowerBound(line.data, review.viewEnd) + 1);
            line.series.data = line.data.slice(first, last);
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

    // Where a reading is drawn on the chart, as Smoothie scaled it.
    function valueToY(entry, value) {
        var chart = entry.chart;
        if (!chart.currentValueRange) {
            return chart.clientHeight / 2;
        }
        return chart.clientHeight * (1 - (value - chart.currentVisMinValue) / chart.currentValueRange);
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

    // Sets the chart's scale to fit every reading of its timers in the period, so the lines don't jump about as it's scrolled,
    // and stacked timers are drawn to the same scale.
    function fitScale(entry) {
        var min = Infinity, max = -Infinity;
        entry.lines.forEach(function (line) {
            if (line.data.length > 0) {
                min = Math.min(min, line.min);
                max = Math.max(max, line.max);
            }
        });
        if (min <= max) {
            var padding = Math.max(1, (max - min) * 0.05);
            entry.chart.options.minValue = min - padding;
            entry.chart.options.maxValue = max + padding;
        } else {
            entry.chart.options.minValue = 0;
            entry.chart.options.maxValue = 1;
        }
    }

    // Grid lines at round times of the chart's clock, labelled along the bottom. With a clock that restarted part way through,
    // each segment is gridded by its own readings.
    function drawGrid(review, entry, context, chartWidth, chartHeight) {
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
                    context.fillText(text, x + 3, chartHeight - 3);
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
                    drawLabel(context, line.name + '  ' + (reading ? Math.round(reading[1]) : '–'), hoverX, labelY, colours.text, chartWidth, line.colour);
                    if (reading) {
                        context.fillStyle = line.colour;
                        context.strokeStyle = '#000000';
                        context.lineWidth = 2;
                        context.beginPath();
                        context.arc(timeToX(review, entry, reading[0]), valueToY(entry, reading[1]), 4, 0, Math.PI * 2);
                        context.stroke();
                        context.fill();
                    }
                });
            } else {
                var line = entry.lines[0];
                var nearest = nearestValue(line.data, review.hoverTime);
                var text = formatClock(line.clock, review.hoverTime, true) + (nearest ? '  ' + Math.round(nearest[1]) : '');
                drawLabel(context, text, hoverX, chartHeight - 52, colours.text, chartWidth);
            }
        }

        context.restore();
    }

    // Tells .NET what's in view, at most every 100ms while scrolling.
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
        }, 100);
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
            var distance = reading ? Math.abs(valueToY(entry, reading[1]) - y) : Infinity;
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
        if (best) {
            review.dotNet.invokeMethodAsync('OnDetectionClicked', best.id);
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
                        review.viewEnd = drag.viewEnd - dx * review.millisPerPixel;
                        clampView(review);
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
                    var panDelta = Math.abs(e.deltaX) > Math.abs(e.deltaY) ? e.deltaX : delta;
                    review.viewEnd += panDelta * review.millisPerPixel;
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
                disposed: false
            };
            review.resizeObserver = new ResizeObserver(function () {
                scheduleRender(review);
            });
            return review;
        },

        // A chart showing the timers given ({ id, name, colour }): one for a chart per timer, or several stacked on it.
        addChart: function (review, canvas, timers) {
            timers = (timers || []).filter(function (timer) { return !review.lines.has(timer.id); });
            if (timers.length === 0) {
                return;
            }
            var chart = new SmoothieChart({
                millisPerPixel: review.millisPerPixel,
                responsive: true,
                // The view is fixed while reviewing, so show a new scale straight away rather than easing into it.
                scaleSmoothing: 1,
                grid: { fillStyle: 'transparent', strokeStyle: colours.grid, verticalSections: 0, borderVisible: false },
                labels: { fillStyle: colours.text, fontSize: 11 },
                horizontalLines: []
            });
            // Smoothie normally gets its canvas from streamTo, which would start it streaming live.
            chart.canvas = canvas;
            var entry = { canvas: canvas, chart: chart, lines: [], detections: [] };
            var fill = timers.length === 1 ? lineFill : undefined;
            timers.forEach(function (timer) {
                var series = new TimeSeries();
                chart.addTimeSeries(series, { lineWidth: lineWidth, strokeStyle: timer.colour, fillStyle: fill });
                var line = {
                    timerId: timer.id,
                    name: timer.name,
                    colour: timer.colour,
                    entry: entry,
                    series: series,
                    data: [],
                    min: Infinity,
                    max: -Infinity,
                    clock: { mode: 'utc', segments: [] }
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
            var min = Infinity, max = -Infinity;
            for (var i = 0; i < times.length; i++) {
                data[i] = [times[i], values[i]];
                if (values[i] < min) min = values[i];
                if (values[i] > max) max = values[i];
            }
            line.data = data;
            line.min = min;
            line.max = max;
            fitScale(line.entry);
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

        // The stored range the view is kept within.
        setRange: function (review, start, end) {
            review.start = start;
            review.end = end;
            clampView(review);
            scheduleRender(review);
        },

        showRange: function (review, start, end) {
            review.millisPerPixel = Math.max(minMillisPerPixel, (end - start) / width(review));
            review.viewEnd = end;
            clampView(review);
            scheduleRender(review);
        },

        centreOn: function (review, time) {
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
