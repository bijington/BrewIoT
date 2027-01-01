const profileForm = document.querySelector("#profile");
profileForm.addEventListener("input", event => {
    if (!event.target.name.startsWith("Editor.")) return;
    document.querySelector("#dirty").hidden = false;
    document.querySelectorAll(".book form:not(#profile) button").forEach(button => button.disabled = true);
});
