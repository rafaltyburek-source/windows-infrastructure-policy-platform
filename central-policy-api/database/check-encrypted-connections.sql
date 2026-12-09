SET NOCOUNT ON;

SELECT
    @@SERVERNAME AS ServerName,
    DB_NAME() AS DatabaseName,
    @@SPID AS SessionId,
    c.net_transport AS NetworkTransport,
    c.auth_scheme AS AuthenticationScheme,
    c.encrypt_option AS EncryptionEnabled,
    c.client_net_address AS ClientAddress,
    c.local_net_address AS ServerAddress,
    c.local_tcp_port AS ServerPort,
    CASE
        WHEN c.net_transport = N'TCP'
             AND c.encrypt_option = N'TRUE'
            THEN N'PASS - this TCP connection is encrypted'
        WHEN c.net_transport <> N'TCP'
            THEN N'CHECK - reconnect using TCP and run the script again'
        ELSE N'FAIL - this TCP connection is not encrypted'
    END AS VerificationResult
FROM sys.dm_exec_connections AS c
WHERE c.session_id = @@SPID;

IF HAS_PERMS_BY_NAME(NULL, N'SERVER', N'VIEW SERVER STATE') = 1
   OR HAS_PERMS_BY_NAME(NULL, N'SERVER', N'VIEW SERVER PERFORMANCE STATE') = 1
BEGIN
    SELECT
        c.session_id AS SessionId,
        s.login_name AS LoginName,
        s.host_name AS ClientHost,
        s.program_name AS ClientProgram,
        c.net_transport AS NetworkTransport,
        c.encrypt_option AS EncryptionEnabled,
        c.client_net_address AS ClientAddress,
        c.connect_time AS ConnectedAt
    FROM sys.dm_exec_connections AS c
    INNER JOIN sys.dm_exec_sessions AS s
        ON s.session_id = c.session_id
    WHERE s.is_user_process = 1
    ORDER BY c.encrypt_option, c.connect_time;

    SELECT
        c.net_transport AS NetworkTransport,
        c.encrypt_option AS EncryptionEnabled,
        COUNT_BIG(*) AS ConnectionCount
    FROM sys.dm_exec_connections AS c
    INNER JOIN sys.dm_exec_sessions AS s
        ON s.session_id = c.session_id
    WHERE s.is_user_process = 1
    GROUP BY c.net_transport, c.encrypt_option
    ORDER BY c.net_transport, c.encrypt_option;
END
ELSE
BEGIN
    PRINT N'The login can verify its own connection only. Viewing all active connections requires VIEW SERVER STATE or VIEW SERVER PERFORMANCE STATE.';
END;
