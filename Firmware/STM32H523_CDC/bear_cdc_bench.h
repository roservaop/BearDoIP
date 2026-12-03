#ifndef BEAR_CDC_BENCH_H
#define BEAR_CDC_BENCH_H
#include <stddef.h>
#include <stdint.h>
typedef void (*bear_cdc_emit_fn)(const char *, size_t);
void bear_cdc_reset(void);
void bear_cdc_feed(const uint8_t *data, size_t len, bear_cdc_emit_fn emit);
#endif
