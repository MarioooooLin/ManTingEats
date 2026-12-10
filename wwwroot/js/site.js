// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.

// 日期選擇器（v12）：系統內建日曆的大小由 iOS 決定、無法放大，改用 flatpickr 並在 site.css 放大，方便在 iPad 上用手指點選
(function () {
    if (typeof flatpickr === 'undefined') {
        return;
    }

    var locale = Object.assign({}, flatpickr.l10ns.zh_tw, { firstDayOfWeek: 1 });

    // 選填欄位（例如查詢條件）要能清空；flatpickr 的欄位為唯讀、無法直接刪字，因此在日曆下方加「清除」
    function addClearButton(fp) {
        var footer = document.createElement('div');
        footer.className = 'flatpickr-footer';
        var button = document.createElement('button');
        button.type = 'button';
        button.className = 'btn btn-outline-secondary btn-sm';
        button.textContent = '清除';
        button.addEventListener('click', function () {
            fp.clear();
            fp.close();
        });
        footer.appendChild(button);
        fp.calendarContainer.appendChild(footer);
    }

    // 查詢表單（data-auto-submit，v40）：選完日期直接查詢，不必再按「查詢」
    function autoSubmitForm(input) {
        return input.form && input.form.hasAttribute('data-auto-submit') ? input.form : null;
    }

    document.querySelectorAll('input[type="date"], input[type="datetime-local"]').forEach(function (input) {
        var withTime = input.type === 'datetime-local';
        // 可選範圍沿用 min／max 屬性（v40）：超出範圍的日期在日曆上不能點，年份打錯也選不到
        var minDate = input.getAttribute('min') || null;
        var maxDate = input.getAttribute('max') || null;
        var form = autoSubmitForm(input);
        var initialValue = input.value;
        // 改為文字欄位，避免瀏覽器同時跳出系統日曆；送出的值格式與原本相同，後端不需修改
        input.type = 'text';
        if (withTime) {
            // 伺服器輸出的 datetime-local 值帶秒數（2026-10-10T19:00:00.000），只取到分鐘才能依 dateFormat 解析
            input.value = input.value.substring(0, 16);
        }

        flatpickr(input, {
            locale: locale,
            disableMobile: true,   // 預設在手機／平板改用系統日曆，那樣就無法放大
            enableTime: withTime,
            time_24hr: true,
            dateFormat: withTime ? 'Y-m-d\\TH:i' : 'Y-m-d',
            // 日期時間另以易讀格式顯示（不含 T），實際送出的仍是上面的 dateFormat
            altInput: withTime,
            altFormat: 'Y-m-d H:i',
            minDate: minDate,
            maxDate: maxDate,
            onReady: function (selectedDates, dateStr, fp) {
                if (!input.required && !input.hasAttribute('data-val-required')) {
                    addClearButton(fp);
                }
            },
            onChange: function (selectedDates, dateStr) {
                if (form && dateStr !== initialValue) {
                    form.submit();
                }
            }
        });
    });

    // 起訖日篩選（v40，見 _DateRangeFilter）：同一個日曆先點開始日、再點結束日，點完第二天才查詢，
    // 避免每改一端就重新載入一次；只點一天就關閉日曆時查那一天。日曆會自動排好先後（後端也會再對調）
    document.querySelectorAll('input[data-date-range]').forEach(function (input) {
        var form = input.form;
        var startInput = form.querySelector('input[name="start"]');
        var endInput = form.querySelector('input[name="end"]');
        var initialDates = [startInput.value, endInput.value].filter(Boolean);

        function submitRange(start, end) {
            startInput.value = start;
            endInput.value = end;
            form.submit();
        }

        flatpickr(input, {
            locale: Object.assign({}, locale, { rangeSeparator: ' ～ ' }),
            disableMobile: true,
            mode: 'range',
            dateFormat: 'Y-m-d',
            defaultDate: initialDates,
            minDate: input.dataset.min || null,
            maxDate: input.dataset.max || null,
            onReady: function (selectedDates, dateStr, fp) {
                // 只填一端（例如「某天以後」）時仍顯示出來，不會像沒有條件
                if (initialDates.length === 1) {
                    input.value = (startInput.value || '…') + ' ～ ' + (endInput.value || '…');
                }
                addClearButton(fp);
            },
            onChange: function (selectedDates, dateStr, fp) {
                if (selectedDates.length === 2) {
                    submitRange(fp.formatDate(selectedDates[0], 'Y-m-d'), fp.formatDate(selectedDates[1], 'Y-m-d'));
                } else if (selectedDates.length === 0 && initialDates.length > 0) {
                    submitRange('', '');   // 按「清除」：不限日期
                }
            },
            onClose: function (selectedDates, dateStr, fp) {
                if (selectedDates.length === 1) {
                    var day = fp.formatDate(selectedDates[0], 'Y-m-d');
                    submitRange(day, day);
                }
            }
        });
    });
})();

// 整列（或整張卡片）可點（v25、v26）：有 data-href 的元素點任一處即前往該網址，
// iPad 上不必瞄準小按鈕；點到其中的連結、按鈕或表單元件時交給它們自己處理；拖曳把手（v40 菜單排序）也不算點列
document.addEventListener('click', function (event) {
    var target = event.target.closest('[data-href]');
    if (!target || event.target.closest('a, button, input, select, textarea, label, form, .drag-handle')) {
        return;
    }
    location.href = target.dataset.href;
});

// 防連點（v48）：form 加 data-submit-once 即可，送出後停用送出鈕並改「處理中...」，網路慢時不會重複送出。
// 監聽在 bubble 階段，讓表單自己的 onsubmit="return confirm(...)" 先跑；按「取消」時 defaultPrevented 為 true，不鎖按鈕。
// 事件委派在 document 上，手機點單佇列局部重載（innerHTML 置換）後的新表單同樣有效
document.addEventListener('submit', function (event) {
    var form = event.target;
    if (event.defaultPrevented || !form.matches || !form.matches('[data-submit-once]')) {
        return;
    }
    if (form.dataset.submitting === 'true') {
        event.preventDefault();
        return;
    }
    form.dataset.submitting = 'true';
    var button = event.submitter || form.querySelector('button[type="submit"]');
    if (button) {
        button.dataset.originalText = button.textContent;
        button.textContent = '處理中...';
        button.disabled = true;
    }
});

// Safari 按上一頁會從 bfcache 還原整頁（連同「處理中...」的狀態）：還原防連點標記、按鈕與文字。
// 只還原有 data-original-text 的按鈕，不碰 v40 data-create-cooldown 自己的停用
window.addEventListener('pageshow', function (event) {
    if (!event.persisted) {
        return;
    }
    document.querySelectorAll('[data-submit-once]').forEach(function (form) {
        delete form.dataset.submitting;
        form.querySelectorAll('button[data-original-text]').forEach(function (button) {
            button.textContent = button.dataset.originalText;
            button.disabled = false;
            delete button.dataset.originalText;
        });
    });
});
