window.dynastyStorage = {
    getUsername: () => localStorage.getItem("sleeperUsername"),
    getLeagueId: () => localStorage.getItem("sleeperLeagueId"),
    saveUsername: username => {
        const previousUsername = localStorage.getItem("sleeperUsername");
        if (previousUsername !== username) {
            localStorage.removeItem("sleeperLeagueId");
            localStorage.removeItem("sleeperLeagueSummaries");
        }
        localStorage.setItem("sleeperUsername", username);
    },
    saveLeagueId: leagueId => localStorage.setItem("sleeperLeagueId", leagueId),
    getLeagueSummaries: () => localStorage.getItem("sleeperLeagueSummaries"),
    saveLeagueSummaries: json => localStorage.setItem("sleeperLeagueSummaries", json),
    clearLeagueSummaries: () => localStorage.removeItem("sleeperLeagueSummaries")
};
