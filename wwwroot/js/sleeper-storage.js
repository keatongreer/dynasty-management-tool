window.dynastyStorage = {
    getUsername: () => localStorage.getItem("sleeperUsername"),
    getLeagueId: () => localStorage.getItem("sleeperLeagueId"),
    saveUsername: username => {
        const previousUsername = localStorage.getItem("sleeperUsername");
        if (previousUsername !== username) {
            localStorage.removeItem("sleeperLeagueId");
        }
        localStorage.setItem("sleeperUsername", username);
    },
    saveLeagueId: leagueId => localStorage.setItem("sleeperLeagueId", leagueId)
};
