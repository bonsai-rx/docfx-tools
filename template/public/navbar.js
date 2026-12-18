export default {
    init: function() {
        const logo = document.querySelector("a.navbar-brand");
        const style = document.querySelector('link[rel="stylesheet"][href$="public/main.css"]');
        if (!logo || !style) return;

        const home = new URL("../index.html", style.href).href;
        if (logo.href === home) return;

        const textNodes = Array.from(logo.childNodes).filter(node => node.nodeType === Node.TEXT_NODE);
        const name = textNodes.map(node => node.textContent).join("").trim();
        if (!name) return;

        const link = document.createElement("a");
        link.className = "navbar-brand";
        link.href = home;
        link.textContent = name;

        textNodes.forEach(node => node.remove());
        logo.classList.add("me-2");
        logo.after(link);
    }
}
