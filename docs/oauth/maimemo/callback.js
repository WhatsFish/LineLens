(() => {
  const params = new URLSearchParams(location.search);
  const fragment = location.hash;
  if (!location.search && !fragment) return;
  history.replaceState(null, "", location.pathname);

  const title = document.querySelector("h1");
  const message = document.querySelector("p");
  const open = document.querySelector("button");
  const code = params.get("code");
  const state = params.get("state");
  const error = params.get("error");
  const issuer = "https://accounts.maimemo.com/oidc";
  const duplicate = ["state", "code", "error", "iss"].some(key => params.getAll(key).length > 1);
  const wrongIssuer = params.has("iss") && params.get("iss") !== issuer;
  const invalidResponse = params.has("error") ? !error || params.has("code") : !code;
  if (fragment || !state || duplicate || wrongIssuer || invalidResponse ||
      params.has("access_token") || params.has("refresh_token") || params.has("id_token")) {
    title.textContent = "无法识别授权结果";
    message.textContent = "请关闭此页，回到 LineLens 重新连接墨墨。";
    return;
  }

  // The initiating client verifies state and redeems the code with PKCE.
  const result = new URLSearchParams({ state });
  if (error) {
    const cancelled = error === "access_denied";
    result.set("error", cancelled ? "access_denied" : "authorization_failed");
    title.textContent = cancelled ? "已取消授权" : "墨墨授权未完成";
    message.textContent = "返回 LineLens 后可以重新连接。";
  } else {
    result.set("code", code);
    title.textContent = "返回 LineLens 完成连接";
    message.textContent = "点击下方按钮，在浏览器提示时允许打开 LineLens。请在单词本中查看连接结果。";
  }
  open.hidden = false;
  open.addEventListener("click", () => {
    message.textContent = "如果应用没有打开，请检查是否已安装支持墨墨登录的 LineLens 版本，再从单词本重新连接。";
    location.assign("studio.linelens:/oauth/maimemo?" + result.toString());
  });
})();
