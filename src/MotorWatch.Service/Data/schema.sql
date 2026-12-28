CREATE TABLE motors (
    id                varchar(50)   NOT NULL CONSTRAINT pk_motors PRIMARY KEY,
    name              nvarchar(100) NOT NULL,
    location          nvarchar(100) NOT NULL,
    rated_amps        decimal(7, 2) NOT NULL,
    service_factor    decimal(3, 2) NOT NULL,
    max_temperature_c decimal(5, 1) NOT NULL
);

-- The primary key does two jobs. It stops a resent message from being stored twice,
-- and it keeps each motor's readings together in time order, which is how they are read.
CREATE TABLE readings (
    motor_id      varchar(50)   NOT NULL CONSTRAINT fk_readings_motors REFERENCES motors (id),
    recorded_at   datetime2(3)  NOT NULL,
    amps_a        decimal(7, 2) NOT NULL,
    amps_b        decimal(7, 2) NOT NULL,
    amps_c        decimal(7, 2) NOT NULL,
    temperature_c decimal(5, 1) NOT NULL,
    CONSTRAINT pk_readings PRIMARY KEY CLUSTERED (motor_id, recorded_at)
);

CREATE TABLE alerts (
    id        int           NOT NULL IDENTITY CONSTRAINT pk_alerts PRIMARY KEY,
    motor_id  varchar(50)   NOT NULL CONSTRAINT fk_alerts_motors REFERENCES motors (id),
    kind      varchar(30)   NOT NULL,
    message   nvarchar(200) NOT NULL,
    opened_at datetime2(3)  NOT NULL,
    closed_at datetime2(3)  NULL
);

-- A motor can have many past alerts of one kind, but only one that is still open.
CREATE UNIQUE INDEX ux_alerts_open ON alerts (motor_id, kind) WHERE closed_at IS NULL;

INSERT INTO motors (id, name, location, rated_amps, service_factor, max_temperature_c) VALUES
    ('pump-1',       N'Supply pump, 30 HP',    N'Mechanical room', 32, 1.15, 130),
    ('compressor-1', N'Air compressor, 25 HP', N'Shop floor',      27, 1.15, 130),
    ('fan-1',        N'Exhaust fan, 10 HP',    N'Rooftop',         11, 1.15, 130),
    ('conveyor-1',   N'Conveyor, 7.5 HP',      N'Loading dock',     9, 1.15, 130);
