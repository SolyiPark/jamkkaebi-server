package com.example.jamkkaebi.support;

import java.time.Clock;
import java.time.Duration;
import java.time.Instant;
import java.time.LocalDateTime;
import java.time.ZoneId;

/**
 * 테스트가 옮길 수 있는 KST 시계. 14일 만료·자정 리셋을 기다리지 않고 확인하기 위해 쓴다.
 */
public class MutableClock extends Clock {

    private static final ZoneId KST = ZoneId.of("Asia/Seoul");

    private volatile Instant instant;
    // 읽을 때마다 이만큼 흐른다. 0 이면 멈춰 있다. 한 요청 안에서 시각을 두 번 읽는 코드가 자정을 사이에 두고 어긋나는지 볼 때 쓴다
    private volatile Duration tickEachRead = Duration.ZERO;

    public MutableClock(LocalDateTime start) {
        set(start);
    }

    public void set(LocalDateTime dateTime) {
        this.instant = dateTime.atZone(KST).toInstant();
    }

    public void advance(Duration duration) {
        this.instant = instant.plus(duration);
    }

    /** 읽을 때마다 {@code tick} 만큼 흐르게 한다. {@link Duration#ZERO} 로 다시 멈춘다. */
    public void tickEachRead(Duration tick) {
        this.tickEachRead = tick;
    }

    @Override
    public ZoneId getZone() {
        return KST;
    }

    @Override
    public Clock withZone(ZoneId zone) {
        throw new UnsupportedOperationException("테스트 시계는 KST 고정입니다.");
    }

    @Override
    public synchronized Instant instant() {
        Instant read = instant;
        if (!tickEachRead.isZero()) {
            instant = read.plus(tickEachRead);
        }
        return read;
    }
}
