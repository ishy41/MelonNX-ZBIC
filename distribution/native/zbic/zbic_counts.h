/* SPDX-License-Identifier: GPL-3.0-only
 * Binary interpolative count decoding adapted from Mars7x's Echora.
 * See README.md for the source revision and licensing.
 */

#include <stdint.h>

/* Consume bytes from the end of the description, keeping at least 40 bits
 * available where the input allows. The divisions remove mixed-radix digits. */
static uint64_t ZBIC_refill(uint64_t state, const uint8_t* bytes, size_t* unread)
{
    while (*unread != 0 && state < (UINT64_C(1) << 40)) {
        state = (state << 8) | bytes[(*unread)--];
    }
    return state;
}

static unsigned ZBIC_readDigit(uint64_t* state, unsigned radix,
                               const uint8_t* bytes, size_t* unread)
{
    unsigned digit = (unsigned)(*state % radix);
    *state = ZBIC_refill(*state / radix, bytes, unread);
    return digit;
}

/* Decode midpoints in right-first preorder. Equal endpoints imply that all
 * cumulative counts between them are identical and consume no digits. */
static void ZBIC_readMidpoints(unsigned* cumulative, unsigned low, unsigned high,
                               uint64_t* state, const uint8_t* bytes, size_t* unread)
{
    if (high - low < 2) {
        return;
    }

    unsigned first = cumulative[low];
    unsigned last = cumulative[high];
    if (first == last) {
        for (unsigned i = low + 1; i < high; ++i) {
            cumulative[i] = first;
        }
        return;
    }

    unsigned middle = (low + high) / 2;
    cumulative[middle] = first + ZBIC_readDigit(state, last - first + 1, bytes, unread);
    ZBIC_readMidpoints(cumulative, middle, high, state, bytes, unread);
    ZBIC_readMidpoints(cumulative, low, middle, state, bytes, unread);
}

static size_t ZBIC_readCounts(short* counts, unsigned* maxSymbol, unsigned* tableLog,
                              const void* data, size_t size)
{
    const uint8_t* bytes = (const uint8_t*)data;
    if (size == 0) {
        return ERROR(corruption_detected);
    }

    size_t unread = bytes[0] & 0x7f;
    size_t descriptionSize = unread + 1;
    int lowProbability = bytes[0] >> 7;
    if (descriptionSize >= size) {
        return ERROR(corruption_detected);
    }

    uint64_t state = ZBIC_refill(0, bytes, &unread);
    unsigned lastSymbol = 1 + ZBIC_readDigit(&state, 52, bytes, &unread);
    if (lastSymbol > *maxSymbol) {
        return ERROR(maxSymbolValue_tooSmall);
    }
    unsigned log = 5 + ZBIC_readDigit(&state, 8, bytes, &unread);
    unsigned weight = 1u << log;
    unsigned endpoint = 1 + ZBIC_readDigit(&state, weight, bytes, &unread);
    if (lowProbability) {
        endpoint += lastSymbol + 1;
    }

    /* A radix of 52 caps the last symbol at 52 and the tree at 64 slots. */
    unsigned slots = 2;
    while (slots <= lastSymbol) {
        slots *= 2;
    }
    unsigned cumulative[65] = {0};
    cumulative[slots] = endpoint;
    ZBIC_readMidpoints(cumulative, 0, slots, &state, bytes, &unread);
    /* The final (0, 0, 1) step discards one digit when the endpoints differ. */
    if (cumulative[1] != 0) {
        ZBIC_readDigit(&state, cumulative[1] + 1, bytes, &unread);
    }
    if (unread != 0) {
        return ERROR(corruption_detected);
    }

    unsigned sum = 0;
    for (unsigned symbol = 0; symbol <= lastSymbol; ++symbol) {
        int count = (int)(cumulative[symbol + 1] - cumulative[symbol]) - lowProbability;
        counts[symbol] = (short)count;
        sum += (unsigned)(count < 0 ? -count : count);
    }
    if (sum != weight) {
        return ERROR(corruption_detected);
    }
    for (unsigned symbol = lastSymbol + 1; symbol <= *maxSymbol; ++symbol) {
        counts[symbol] = 0;
    }

    *tableLog = log;
    *maxSymbol = lastSymbol;
    return descriptionSize;
}
