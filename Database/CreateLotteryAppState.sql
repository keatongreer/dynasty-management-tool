IF OBJECT_ID(N'dbo.LotteryAppState', N'U') IS NULL
BEGIN
	CREATE TABLE dbo.LotteryAppState
	(
		StateId tinyint NOT NULL CONSTRAINT PK_LotteryAppState PRIMARY KEY,
		Payload nvarchar(max) NOT NULL,
		UpdatedAt datetime2(7) NOT NULL CONSTRAINT DF_LotteryAppState_UpdatedAt DEFAULT SYSUTCDATETIME(),
		CONSTRAINT CK_LotteryAppState_StateId CHECK (StateId = 1),
		CONSTRAINT CK_LotteryAppState_Payload CHECK (ISJSON(Payload) = 1)
	);
END;
