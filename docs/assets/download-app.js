// === [CK12] START ===
// Logic giao diện cho Trang tải NetOps v2 (docs/index.html) - Hallmark Terminal Redesign.
// Đọc dữ liệu từ window.NETOPS_RELEASE_CONFIG (docs/assets/release-config.js), vẽ QR SVG ngoại tuyến qua window.NetOpsQr.

(function () {
  "use strict";

  const cfg = window.NETOPS_RELEASE_CONFIG;
  if (!cfg) return;

  const SHA256_REGEX = /^[a-f0-9]{64}$/i;
  const baseUrl = cfg.releaseDownloadBaseUrl.replace(/\/+$/, "");
  const el = (id) => document.getElementById(id);
  const assetUrl = (fileName) => `${baseUrl}/${encodeURIComponent(fileName)}`;
  const isValidSha256 = (value) => typeof value === "string" && SHA256_REGEX.test(value.trim());

  // [CK12] Inline SVG icons nhất quán stroke-width=1.75 (không dùng emoji làm icon hệ thống)
  const ICONS = {
    windows: `<svg class="icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="3" y="3" width="8" height="8" rx="1"></rect><rect x="13" y="3" width="8" height="8" rx="1"></rect><rect x="3" y="13" width="8" height="8" rx="1"></rect><rect x="13" y="13" width="8" height="8" rx="1"></rect></svg>`,
    archive: `<svg class="icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polyline points="21 8 21 21 3 21 3 8"></polyline><rect x="1" y="3" width="22" height="5" rx="1"></rect><line x1="10" y1="12" x2="14" y2="12"></line></svg>`,
    linux: `<svg class="icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polyline points="4 17 10 11 4 5"></polyline><line x1="12" y1="19" x2="20" y2="19"></line></svg>`,
    download: `<svg class="icon-sm" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"></path><polyline points="7 10 12 15 17 10"></polyline><line x1="12" y1="15" x2="12" y2="3"></line></svg>`,
    check: `<svg class="icon-sm" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polyline points="20 6 9 17 4 12"></polyline></svg>`,
    alert: `<svg class="icon-sm" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="12" cy="12" r="10"></circle><line x1="12" y1="8" x2="12" y2="12"></line><line x1="12" y1="16" x2="12.01" y2="16"></line></svg>`
  };

  let toastTimer = null;
  function showToast(message) {
    const toast = el("copy-toast");
    if (!toast) return;
    toast.textContent = message;
    toast.classList.add("is-visible");
    window.clearTimeout(toastTimer);
    toastTimer = window.setTimeout(() => toast.classList.remove("is-visible"), 2600);
  }

  // [CK12] Cancellable button copy feedback (không gây layout shift, không phụ thuộc animationend)
  const btnTimers = new WeakMap();
  function flashCopiedButton(button) {
    if (!button) return;
    if (!button.dataset.origHtml) {
      button.dataset.origHtml = button.innerHTML;
    }
    window.clearTimeout(btnTimers.get(button));
    button.classList.add("btn-copied");
    button.innerHTML = `${ICONS.check}<span>Đã chép</span>`;
    const timer = window.setTimeout(() => {
      button.classList.remove("btn-copied");
      button.innerHTML = button.dataset.origHtml;
    }, 1800);
    btnTimers.set(button, timer);
  }

  async function copyText(text, label, sourceBtn) {
    try {
      if (navigator.clipboard && window.isSecureContext) {
        await navigator.clipboard.writeText(text);
      } else {
        const tmp = document.createElement("textarea");
        tmp.value = text;
        tmp.setAttribute("readonly", "");
        tmp.style.position = "fixed";
        tmp.style.opacity = "0";
        document.body.appendChild(tmp);
        tmp.select();
        document.execCommand("copy");
        document.body.removeChild(tmp);
      }
      flashCopiedButton(sourceBtn);
      showToast(`Đã sao chép ${label}`);
    } catch {
      showToast("Không thể tự sao chép: vui lòng bôi đen và nhấn Ctrl+C.");
    }
  }

  // [CK12] 1. Header, Mobile Menu & Hero Desktop
  const desktopAsset = cfg.assets.find((item) => item.id === "desktop-setup") || cfg.assets[0];
  if (el("header-version")) el("header-version").textContent = cfg.releaseTag;
  if (el("header-releases-link")) el("header-releases-link").href = cfg.releasePageUrl;
  if (el("mobile-releases-link")) el("mobile-releases-link").href = cfg.releasePageUrl;
  if (el("hero-releases-link")) el("hero-releases-link").href = cfg.releasePageUrl;
  if (el("footer-repo-link")) el("footer-repo-link").href = cfg.githubRepoUrl;
  if (el("footer-releases-link")) el("footer-releases-link").href = cfg.releasePageUrl;
  if (el("sha256sums-raw-link")) el("sha256sums-raw-link").href = assetUrl("SHA256SUMS");

  const mobileMenuBtn = el("mobile-menu-btn");
  const mobileNavPanel = el("mobile-nav-panel");
  if (mobileMenuBtn && mobileNavPanel) {
    mobileMenuBtn.addEventListener("click", () => {
      const willOpen = mobileNavPanel.hidden;
      mobileNavPanel.hidden = !willOpen;
      mobileMenuBtn.setAttribute("aria-expanded", willOpen ? "true" : "false");
    });
    mobileNavPanel.querySelectorAll("a").forEach((link) => {
      link.addEventListener("click", () => {
        mobileNavPanel.hidden = true;
        mobileMenuBtn.setAttribute("aria-expanded", "false");
      });
    });
  }

  if (desktopAsset) {
    if (el("hero-download-btn")) el("hero-download-btn").href = assetUrl(desktopAsset.fileName);
    if (el("meta-version")) el("meta-version").textContent = cfg.version;
    if (el("meta-date")) el("meta-date").textContent = cfg.publishedDate;
    if (el("meta-size")) el("meta-size").textContent = desktopAsset.sizeLabel;
    if (el("hero-cta-size") && !desktopAsset.sizeLabel.includes("TODO")) {
      el("hero-cta-size").textContent = desktopAsset.sizeLabel;
    }

    const desktopHashEl = el("hero-desktop-sha256");
    if (desktopHashEl) {
      desktopHashEl.textContent = desktopAsset.sha256;
      desktopHashEl.classList.toggle("is-placeholder", !isValidSha256(desktopAsset.sha256));
    }

    const copyDesktopBtn = el("btn-copy-desktop-sha");
    if (copyDesktopBtn) {
      copyDesktopBtn.addEventListener("click", () => {
        copyText(desktopAsset.sha256, "SHA-256 của NetOps-Desktop-Setup.exe", copyDesktopBtn);
      });
    }
  }

  // [CK12] 2. Khung Mã QR (ưu tiên qrImagePath nếu có; mặc định tự vẽ QR SVG ISO/IEC 18004 ngoại tuyến)
  const isLiveHttpHost =
    window.location.protocol === "https:" ||
    (window.location.protocol === "http:" &&
      !/^(localhost|127\.0\.0\.1)$/i.test(window.location.hostname));
  const effectiveQrUrl = isLiveHttpHost
    ? `${window.location.origin}${window.location.pathname}`
    : cfg.qrTargetUrl;

  const qrFrame = el("qr-frame");
  function renderLiveQr(container, targetUrl) {
    if (window.NetOpsQr && typeof window.NetOpsQr.renderSvg === "function") {
      try {
        container.innerHTML = window.NetOpsQr.renderSvg(targetUrl, {
          size: 400,
          margin: 4,
          label: `Mã QR tải NetOps v2 (${targetUrl})`
        });
        return;
      } catch (err) {
        console.error("Không thể tạo mã QR SVG:", err);
      }
    }
    container.innerHTML = `<p class="qr-fallback-text">Không thể tạo mã QR cho ${targetUrl}. Vui lòng sao chép liên kết bên dưới.</p>`;
  }

  if (qrFrame) {
    qrFrame.innerHTML = "";
    if (cfg.qrImagePath && cfg.qrImagePath.trim() !== "") {
      const img = document.createElement("img");
      img.className = "qr-image";
      img.width = 400;
      img.height = 400;
      img.src = cfg.qrImagePath.trim();
      img.alt = `Mã QR tải NetOps v2 (${effectiveQrUrl})`;
      img.addEventListener("error", () => {
        renderLiveQr(qrFrame, effectiveQrUrl);
      });
      qrFrame.appendChild(img);
    } else {
      renderLiveQr(qrFrame, effectiveQrUrl);
    }
  }

  if (el("qr-target-url")) el("qr-target-url").textContent = effectiveQrUrl;
  const copyQrUrlBtn = el("btn-copy-qr-url");
  if (copyQrUrlBtn) {
    copyQrUrlBtn.addEventListener("click", () => copyText(effectiveQrUrl, "đường dẫn QR", copyQrUrlBtn));
  }

  // [CK12] 3. Dựng 3 dòng gói Agent (man-page ledger rows, không dùng icon card lặp)
  const agentGrid = el("agent-cards-grid");
  function pickAgentIcon(item) {
    if (item.id.includes("linux")) return ICONS.linux;
    if (item.fileName.endsWith(".zip")) return ICONS.archive;
    return ICONS.windows;
  }

  if (agentGrid) {
    agentGrid.innerHTML = "";
    cfg.assets
      .filter((item) => item.kind === "agent")
      .forEach((item) => {
        const row = document.createElement("article");
        row.className = "agent-row";
        row.innerHTML = `
          <div class="agent-row-id">
            <div class="agent-row-meta">
              <span aria-hidden="true">${pickAgentIcon(item)}</span>
              <span class="badge"></span>
            </div>
            <h3 class="agent-card-title"></h3>
            <code class="agent-card-file"></code>
          </div>
          <p class="agent-card-desc"></p>
          <span class="file-size-label num"></span>
          <a class="btn btn-secondary btn-sm" rel="noopener">${ICONS.download}<span>Tải gói</span></a>
        `;
        row.querySelector(".badge").textContent = item.platform;
        row.querySelector(".agent-card-title").textContent = item.displayName;
        row.querySelector(".agent-card-file").textContent = item.fileName;
        row.querySelector(".agent-card-desc").textContent = item.description;
        row.querySelector(".file-size-label").textContent = item.sizeLabel;
        row.querySelector("a").href = assetUrl(item.fileName);
        agentGrid.appendChild(row);
      });
  }

  // [CK12] 4. Dựng bảng kiểm tra SHA256SUMS (có data-label cho mobile stacked rows <= 54rem)
  const tbody = el("checksum-table-body");
  const allHashesValid = cfg.assets.every((item) => isValidSha256(item.sha256));
  const statusBadge = el("checksum-status-badge");
  if (statusBadge) {
    if (allHashesValid) {
      statusBadge.className = "status-tag";
      statusBadge.innerHTML = `${ICONS.check}<span>Đã đồng bộ đủ 4 mã SHA-256 thật</span>`;
    } else {
      statusBadge.className = "status-tag badge-warn";
      statusBadge.innerHTML = `${ICONS.alert}<span>Chờ điền SHA-256 thật từ SHA256SUMS</span>`;
    }
  }

  if (tbody) {
    tbody.innerHTML = "";
    cfg.assets.forEach((item) => {
      const tr = document.createElement("tr");
      const valid = isValidSha256(item.sha256);

      const tdFile = document.createElement("td");
      tdFile.className = "file-cell";
      tdFile.setAttribute("data-label", "Tên tệp");
      tdFile.textContent = item.fileName;

      const tdPlatform = document.createElement("td");
      tdPlatform.setAttribute("data-label", "Nền tảng");
      tdPlatform.textContent = item.platform;

      const tdSize = document.createElement("td");
      tdSize.className = "file-size-label tabular";
      tdSize.setAttribute("data-label", "Dung lượng");
      tdSize.textContent = item.sizeLabel;

      const tdHash = document.createElement("td");
      tdHash.setAttribute("data-label", "Mã băm SHA-256");
      const code = document.createElement("code");
      code.className = valid ? "hash-code" : "hash-code is-placeholder";
      code.textContent = item.sha256;
      tdHash.appendChild(code);

      const tdActions = document.createElement("td");
      tdActions.setAttribute("data-label", "Thao tác");
      const actionWrap = document.createElement("div");
      actionWrap.className = "actions-cell";

      const copyBtn = document.createElement("button");
      copyBtn.type = "button";
      copyBtn.className = "btn btn-secondary btn-sm";
      copyBtn.textContent = "Copy SHA-256";
      copyBtn.addEventListener("click", () => copyText(item.sha256, `SHA-256 của ${item.fileName}`, copyBtn));

      const dlLink = document.createElement("a");
      dlLink.className = "btn btn-secondary btn-sm";
      dlLink.href = assetUrl(item.fileName);
      dlLink.rel = "noopener";
      dlLink.innerHTML = `${ICONS.download}<span>Tải</span>`;

      actionWrap.appendChild(copyBtn);
      actionWrap.appendChild(dlLink);
      tdActions.appendChild(actionWrap);

      tr.append(tdFile, tdPlatform, tdSize, tdHash, tdActions);
      tbody.appendChild(tr);
    });
  }

  // [CK12] 5. Công cụ đối chiếu nhanh SHA-256 trực tiếp trên trang
  const assetSelect = el("verify-asset-select");
  const hashInput = el("verify-hash-input");
  const verifyResult = el("verifier-result");
  const clearVerifyBtn = el("btn-clear-verify");

  if (assetSelect && hashInput && verifyResult) {
    cfg.assets.forEach((item) => {
      const opt = document.createElement("option");
      opt.value = item.id;
      opt.textContent = item.fileName;
      assetSelect.appendChild(opt);
    });

    function runHashComparison() {
      const raw = hashInput.value.trim().toLowerCase();
      if (!raw) {
        verifyResult.hidden = true;
        return;
      }

      const selected = cfg.assets.find((a) => a.id === assetSelect.value);
      if (!selected) return;

      verifyResult.hidden = false;
      if (!isValidSha256(selected.sha256)) {
        verifyResult.className = "verifier-result is-pending";
        verifyResult.innerHTML = `${ICONS.alert}<span>Tệp ${selected.fileName} chưa có mã SHA-256 thật trong docs/assets/release-config.js (hoàn thành Bước 5 trước).</span>`;
        return;
      }

      const expected = selected.sha256.trim().toLowerCase();
      if (raw === expected) {
        verifyResult.className = "verifier-result is-match";
        verifyResult.innerHTML = `${ICONS.check}<span>KHỚP 100%: Tệp ${selected.fileName} nguyên vẹn, an toàn để cài đặt.</span>`;
      } else if (!SHA256_REGEX.test(raw)) {
        verifyResult.className = "verifier-result is-pending";
        verifyResult.innerHTML = `${ICONS.alert}<span>Chuỗi vừa dán chưa đủ chuẩn 64 ký tự hex (hiện có ${raw.length} ký tự). Hãy copy lại kết quả từ Get-FileHash / sha256sum.</span>`;
      } else {
        verifyResult.className = "verifier-result is-mismatch";
        verifyResult.innerHTML = `${ICONS.alert}<span>KHÔNG KHỚP SHA-256! Không nên chạy tệp này: hãy tải lại từ GitHub Releases.</span>`;
      }
    }

    hashInput.addEventListener("input", runHashComparison);
    assetSelect.addEventListener("change", runHashComparison);
    if (clearVerifyBtn) {
      clearVerifyBtn.addEventListener("click", () => {
        hashInput.value = "";
        verifyResult.hidden = true;
        hashInput.focus();
      });
    }
  }

  // [CK12] 6. Chuyển tab dùng chung (Agent Terminal & SHA-256 Verification)
  function bindTabGroup(tabAttr, panelAttr) {
    const buttons = document.querySelectorAll(`[${tabAttr}]`);
    const panels = document.querySelectorAll(`[${panelAttr}]`);
    buttons.forEach((btn) => {
      btn.addEventListener("click", () => {
        const key = btn.getAttribute(tabAttr);
        buttons.forEach((b) => {
          const active = b.getAttribute(tabAttr) === key;
          b.classList.toggle("is-active", active);
          b.setAttribute("aria-selected", active ? "true" : "false");
        });
        panels.forEach((p) => {
          p.hidden = p.getAttribute(panelAttr) !== key;
        });
      });
    });
  }

  bindTabGroup("data-agent-tab", "data-agent-panel");
  bindTabGroup("data-verify-tab", "data-verify-panel");

  // [CK12] 7. Nút Copy cho các khối lệnh
  document.querySelectorAll("[data-copy-target]").forEach((btn) => {
    btn.addEventListener("click", () => {
      const targetId = btn.getAttribute("data-copy-target");
      const label = btn.getAttribute("data-copy-label") || "lệnh";
      const targetEl = targetId ? el(targetId) : null;
      if (targetEl) {
        copyText(targetEl.textContent.trim(), label, btn);
      }
    });
  });

  // [CK12] 8. Active Scroll-Spy nhẹ cho thanh điều hướng desktop
  const navLinks = Array.from(document.querySelectorAll(".header-nav .nav-link"));
  if ("IntersectionObserver" in window && navLinks.length > 0) {
    const sections = navLinks
      .map((a) => document.querySelector(a.getAttribute("href")))
      .filter(Boolean);
    const observer = new IntersectionObserver(
      (entries) => {
        entries.forEach((entry) => {
          if (!entry.isIntersecting) return;
          const id = `#${entry.target.id}`;
          navLinks.forEach((a) => a.classList.toggle("is-active", a.getAttribute("href") === id));
        });
      },
      { rootMargin: "-25% 0px -65% 0px" }
    );
    sections.forEach((sec) => observer.observe(sec));
  }
})();
// === [CK12] END ===
