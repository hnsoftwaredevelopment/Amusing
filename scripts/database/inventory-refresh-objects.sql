-- Run with an administrative metadata account. Output contains object names only.
SELECT TABLE_SCHEMA, TABLE_TYPE, COALESCE(ENGINE, '-'), COUNT(*)
FROM information_schema.TABLES
WHERE TABLE_SCHEMA IN ('amusing', 'amusingdev')
GROUP BY 1, 2, 3;

SELECT TRIGGER_SCHEMA, TRIGGER_NAME, EVENT_OBJECT_TABLE
FROM information_schema.TRIGGERS
WHERE TRIGGER_SCHEMA IN ('amusing', 'amusingdev')
ORDER BY 1, 2;

SELECT ROUTINE_SCHEMA, ROUTINE_NAME, ROUTINE_TYPE, SECURITY_TYPE
FROM information_schema.ROUTINES
WHERE ROUTINE_SCHEMA IN ('amusing', 'amusingdev')
ORDER BY 1, 2;

SELECT EVENT_SCHEMA, EVENT_NAME, STATUS
FROM information_schema.EVENTS
WHERE EVENT_SCHEMA IN ('amusing', 'amusingdev')
ORDER BY 1, 2;
