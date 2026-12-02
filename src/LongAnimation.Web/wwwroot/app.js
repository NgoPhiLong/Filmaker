"use strict";

const $ = id => document.getElementById(id);
let token = "";
let stories = [];
let currentJob = null;
let busy = false;
let timer = null;
let shownVideo = null;
let refreshedJob = null;

const names = {
  "validate-studio": "Kiểm tra studio",
  "validate-story": "Kiểm tra story",
  "prompts": "Tạo prompts",
  "build-timeline": "Dựng timeline",
  "render": "Render timeline",
  "produce": "Tạo video"
};
const statuses = {
  running: ["Đang chạy", "running"],
  succeeded: ["Hoàn thành", "success"],
  failed: ["Thất bại", "failed"],
  cancelled: ["Đã hủy", "failed"]
};

function notice(message) {
  $("notice").textContent = message || "";
  $("notice").hidden = !message;
}

async function api(url, options = {}) {
  const headers = { ...options.headers };
  if (token) headers["X-Longanim-Token"] = token;
  const response = await fetch(url, { ...options, headers, cache: "no-store" });
  const text = await response.text();
  let data = null;
  if (text) {
    try { data = JSON.parse(text); }
    catch { throw new Error("Máy chủ trả về dữ liệu không hợp lệ."); }
  }
  if (!response.ok) throw new Error(data?.error || `Yêu cầu thất bại (${response.status}).`);
  return data;
}

function setControls() {
  const selected = !!$("story").value;
  document.querySelectorAll("[data-action]").forEach(button => {
    button.disabled = busy || (button.dataset.action !== "validate-studio" && !selected);
  });
  $("refresh").disabled = busy;
  $("story").disabled = busy || !stories.length;
  $("show-prompts").disabled = busy || !selected;
  $("cancel").disabled = !currentJob || currentJob.status !== "running";
}

function showStoryState() {
  const story = stories.find(item => item.path === $("story").value);
  $("story-state").textContent = story
    ? `${story.hasPrompts ? "Đã có prompts" : "Chưa có prompts"} · ${story.hasTimeline ? "Đã có timeline" : "Chưa có timeline"}`
    : "Chưa có story. Thêm story.json vào studio rồi tải lại.";
  setControls();
}

async function loadStories(selected = $("story").value) {
  const data = await api("/api/stories");
  stories = data.stories;
  $("studio-path").textContent = `Studio: ${data.root}`;
  $("story").replaceChildren();
  if (!stories.length) {
    $("story").add(new Option("Không tìm thấy story", ""));
  } else {
    for (const story of stories) {
      $("story").add(new Option(`${story.title} — ${story.path}`, story.path));
    }
    if (stories.some(story => story.path === selected)) $("story").value = selected;
  }
  showStoryState();
}

function renderJob(job) {
  currentJob = job;
  busy = job?.status === "running";
  if (!job) {
    $("status").textContent = "Sẵn sàng";
    $("status").className = "status idle";
    setControls();
    return;
  }
  const [label, css] = statuses[job.status] || ["Không rõ", "failed"];
  if (busy && job.story && stories.some(story => story.path === job.story)) {
    $("story").value = job.story;
    showStoryState();
  }
  if (shownVideo && shownVideo !== job.id) {
    $("video").removeAttribute("src");
    $("video").load();
    $("video-panel").hidden = true;
    shownVideo = null;
  }
  $("status").textContent = label;
  $("status").className = `status ${css}`;
  $("job-label").textContent = `${names[job.action] || job.action}${job.story ? ` · ${job.story}` : ""}`;
  const log = $("log");
  const wasAtBottom = log.scrollHeight - log.scrollTop - log.clientHeight < 30;
  log.textContent = job.log || (busy ? "Đang bắt đầu…" : "Không có nhật ký.");
  if (wasAtBottom) log.scrollTop = log.scrollHeight;
  if (job.hasVideo && shownVideo !== job.id) {
    const url = `/api/jobs/${encodeURIComponent(job.id)}/video?token=${encodeURIComponent(token)}`;
    $("video").src = url;
    $("download").href = url;
    $("video-panel").hidden = false;
    shownVideo = job.id;
  }
  setControls();
}

async function poll() {
  clearTimeout(timer);
  try {
    const job = await api("/api/jobs/current");
    renderJob(job);
    if (job && job.status !== "running" && refreshedJob !== job.id) {
      await loadStories();
      refreshedJob = job.id;
    }
    if (job?.status === "running") timer = setTimeout(poll, 800);
  } catch (error) {
    notice(`Không cập nhật được tiến trình: ${error.message}. Đang thử lại…`);
    timer = setTimeout(poll, 3000);
  }
}

async function start(action) {
  notice("");
  const crf = $("crf").valueAsNumber;
  if ((action === "render" || action === "produce") && (!Number.isInteger(crf) || crf < 0 || crf > 51)) {
    notice("CRF phải là số nguyên từ 0 đến 51.");
    return;
  }
  if ((action === "render" || action === "produce")
      && !confirm("Video đích sẽ bị ghi đè nếu đã tồn tại. Tiếp tục?")) return;
  busy = true;
  setControls();
  try {
    const request = {
      action, story: $("story").value || null,
      noFileCheck: $("no-file-check").checked,
      placeholders: $("placeholders").checked,
      compose: $("compose").checked,
      music: $("music").value.trim() || null,
      output: $("output").value.trim() || null,
      keepWork: $("keep-work").checked,
      preset: $("preset").value,
      crf: Number.isInteger(crf) ? crf : 18
    };
    const job = await api("/api/jobs", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(request)
    });
    $("video").removeAttribute("src");
    $("video").load();
    $("video-panel").hidden = true;
    shownVideo = null;
    renderJob(job);
    await poll();
  } catch (error) {
    notice(error.message);
    await poll();
  }
}

$("story").addEventListener("change", () => {
  $("prompts-panel").hidden = true;
  showStoryState();
});
$("refresh").addEventListener("click", async () => {
  try { notice(""); await loadStories(); }
  catch (error) { notice(error.message); }
});
document.querySelectorAll("[data-action]").forEach(button => {
  button.addEventListener("click", () => start(button.dataset.action));
});
$("cancel").addEventListener("click", async () => {
  try {
    notice("");
    $("cancel").disabled = true;
    await api(`/api/jobs/${currentJob.id}/cancel`, { method: "POST" });
    $("job-label").textContent = "Đã yêu cầu hủy; đang đợi tác vụ dừng…";
    await poll();
  } catch (error) {
    notice(error.message);
    await poll();
  }
});
$("show-prompts").addEventListener("click", async () => {
  try {
    notice("");
    const result = await api(`/api/prompts?story=${encodeURIComponent($("story").value)}`);
    $("prompts-content").textContent = result.content;
    $("prompts-panel").hidden = false;
  } catch (error) { notice(error.message); }
});
$("close-prompts").addEventListener("click", () => { $("prompts-panel").hidden = true; });

(async () => {
  busy = true;
  setControls();
  try {
    token = (await api("/api/session")).token;
    await loadStories();
    await poll();
  } catch (error) {
    notice(`Không khởi tạo được giao diện: ${error.message}. Hãy tải lại trang.`);
  }
})();
