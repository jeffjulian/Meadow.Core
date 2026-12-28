(function () {
    "use strict";

    function decodeFrame(frameText) {
        return frameText
            .trim()
            .split(/\s+/)
            .map(function (hex) {
                return parseInt(hex, 16) & 0xff;
            });
    }

    document.querySelectorAll(".led-grid[data-frame]").forEach(function (grid) {
        var bytes = decodeFrame(grid.getAttribute("data-frame"));
        if (bytes.length !== 13) {
            return;
        }

        grid.innerHTML = "";
        for (var i = 0; i < 104; i++) {
            var cell = document.createElement("span");
            var lit = ((bytes[i >> 3] >> (i & 7)) & 1) !== 0;
            cell.className = lit ? "led on" : "led";
            cell.setAttribute("aria-hidden", "true");
            grid.appendChild(cell);
        }
    });

    document.querySelectorAll(".code-block").forEach(function (block) {
        var button = block.querySelector(".copy-btn");
        var code = block.querySelector("pre code");
        if (!button || !code) {
            return;
        }

        function showCopied() {
            button.textContent = "Copied";
            window.setTimeout(function () {
                button.textContent = "Copy";
            }, 1600);
        }

        function fallbackCopy(text) {
            var area = document.createElement("textarea");
            area.value = text;
            area.style.position = "fixed";
            area.style.opacity = "0";
            document.body.appendChild(area);
            area.select();
            try {
                document.execCommand("copy");
                showCopied();
            } catch (error) {
                button.textContent = "Select & copy";
            }
            document.body.removeChild(area);
        }

        button.addEventListener("click", function () {
            var text = code.innerText.replace(/\n$/, "");
            if (navigator.clipboard && window.isSecureContext) {
                navigator.clipboard.writeText(text).then(showCopied, function () {
                    fallbackCopy(text);
                });
            } else {
                fallbackCopy(text);
            }
        });
    });
})();
